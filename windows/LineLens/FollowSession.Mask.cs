using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace LineLens;

internal sealed partial class FollowSession
{
    private DispatcherTimer? guard;
    private MaskOverlay? overlay;
    private Window? picker;
    private Rect position;
    private Rect? hint;
    private (VideoWindow Target, Rect Box)? remembered;
    private MaskTile? texture;
    private long confirmed;
    public VideoWindow? MaskTarget { get; private set; }
    public bool IndependentMask { get; private set; }
    public Rect? ManualBox { get; private set; }
    public string MaskLabel => MaskTarget == null ? "遮中文" : ManualBox == null ? "自动遮挡" : "固定遮挡";
    public string SelectionLabel => ManualBox == null ? "框选固定区域…" : "重新框选固定区域…";
    public event Action? MaskChanged;
    public event Action<string>? MaskFailed;

    // Reserve one Windows timer tick for dispatcher scheduling before the 300 ms ceiling.
    private const int ExpireAfter = 280;
    internal Rect? Hint(long now) => Stopwatch.GetElapsedTime(confirmed, now).TotalSeconds < 2 ? hint : null;
    internal bool VisibleMask => overlay?.IsVisible == true;
    internal MaskOverlay? OverlayWindow => overlay;

    public void ToggleMask(VideoWindow target, bool independent)
    {
        if (CancelSelection()) return;
        if (MaskTarget != null) StopMask();
        else SetMask(target, independent, remembered is { } last && last.Target == target ? last.Box : null);
    }

    public void ChangeSource(VideoWindow target)
    {
        if (remembered?.Target != target) remembered = null;
        if (MaskTarget != target) StopMask();
    }

    public void SetMask(VideoWindow target, bool independent, Rect? manual = null, bool choose = false)
    {
        try
        {
            if (Live && Target != target) throw new InvalidOperationException("请先停止当前窗口的跟看。");
            var bounds = MaskOverlay.Bounds(target);
            if (choose) { CancelSelection(); ChooseMask(target, bounds, independent); return; }
            if (manual == null && UseSystemOcr &&
                !Windows.Media.Ocr.OcrEngine.IsLanguageSupported(new Windows.Globalization.Language("zh-Hans-CN")))
                throw new InvalidOperationException("系统 OCR 缺少简体中文语言包，请手动框选区域或切换内置识别。");
            if (manual == null) ClearTile();
            else
            {
                hint = null;
                (overlay ??= new MaskOverlay()).Pin(target, bounds, manual.Value, null, VideoWindow.GetForegroundWindow());
            }
            texture = null;
            remembered = manual is { } box ? (target, box) : null;
            position = bounds;
            MaskTarget = target;
            ManualBox = manual;
            IndependentMask = independent;
            CancelSelection();
            Observe();
            WatchPosition();
            MaskChanged?.Invoke();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or Win32Exception)
        {
            if (MaskTarget != null && !choose) StopMask(ex.Message);
            else
            {
                CancelSelection();
                if (MaskTarget == null)
                {
                    overlay?.Dispose();
                    overlay = null;
                }
                MaskFailed?.Invoke(ex.Message);
            }
        }
    }

    public void StopMask(string? error = null, bool forget = false)
    {
        CancelSelection();
        if (forget || error != null) remembered = null;
        if (MaskTarget == null) return;
        guard?.Stop();
        ClearTile();
        overlay?.Dispose();
        overlay = null;
        texture = null;
        MaskTarget = null;
        ManualBox = null;
        IndependentMask = false;
        Observe();
        MaskChanged?.Invoke();
        if (error != null) MaskFailed?.Invoke($"字幕遮挡已停止：{error}");
    }

    private void ChooseMask(VideoWindow target, Rect bounds, bool independent)
    {
        target.Activate();
        var window = MaskOverlay.SelectArea(bounds, box =>
        {
            try
            {
                if (MaskOverlay.Bounds(target) == bounds) SetMask(target, independent, box);
            }
            catch (Exception ex) when (ex is InvalidOperationException or COMException) { MaskFailed?.Invoke(ex.Message); }
        });
        picker = window;
        var check = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(75) };
        check.Tick += (_, _) =>
        {
            try { if (MaskOverlay.Bounds(target) != bounds) CancelSelection(); }
            catch (Exception ex) when (ex is InvalidOperationException or COMException) { CancelSelection(); }
        };
        window.Closed += (_, _) => { check.Stop(); picker = null; };
        check.Start();
        window.Show();
    }

    public bool CancelSelection()
    {
        if (picker == null) return false;
        picker.Close();
        return true;
    }

    private void ClearTile()
    {
        overlay?.Clear();
        hint = null;
    }

    private void PresentMask(Rect bounds, CaptionFrame frame)
    {
        if (MaskTarget is not { } target) return;
        if (ManualBox is { } box)
        {
            if (frame.Tile != null && texture == null)
            {
                texture = frame.Tile;
                overlay!.Pin(target, MaskOverlay.Bounds(target), box, texture, VideoWindow.GetForegroundWindow());
            }
            return;
        }
        if (bounds != MaskOverlay.Bounds(target) || bounds != position) { ClearTile(); return; }
        if (frame.Tile == null)
        {
            if (frame.Text.Length != 0) ClearTile();
            return;
        }
        confirmed = Stopwatch.GetTimestamp();
        (overlay ??= new MaskOverlay()).Display(target, bounds, frame.Tile);
        hint = frame.Tile.Box;
        WatchPosition();
    }

    private void WatchPosition()
    {
        if (guard == null)
        {
            guard = new DispatcherTimer(DispatcherPriority.Normal);
            guard.Tick += (_, _) =>
            {
                if (MaskTarget is not { } target) return;
                try
                {
                    var bounds = MaskOverlay.Bounds(target);
                    if (ManualBox is { } fixedBox)
                    {
                        position = bounds;
                        overlay!.Pin(target, bounds, fixedBox, texture, VideoWindow.GetForegroundWindow());
                    }
                    else if (bounds != position)
                    {
                        ClearTile();
                        position = bounds;
                        Observe();
                    }
                    if (ManualBox == null && VisibleMask && Stopwatch.GetElapsedTime(confirmed).TotalMilliseconds >= ExpireAfter)
                        overlay?.Clear();
                    WatchPosition();
                }
                catch (TargetUnavailableException ex) when (ex.Hidden && ManualBox != null)
                {
                    overlay?.Clear();
                }
                catch (Exception ex) when (ex is InvalidOperationException or COMException or Win32Exception) { StopMask(ex.Message); }
            };
        }
        double remaining = ExpireAfter - Stopwatch.GetElapsedTime(confirmed).TotalMilliseconds;
        guard.Interval = TimeSpan.FromMilliseconds(ManualBox == null && VisibleMask ? Math.Clamp(remaining, 1, 75) : 75);
        guard.Start();
    }
}
