using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;

namespace LineLens;

internal class LocalPreference
{
    private readonly string? path;
    private readonly string label;
    public bool Enabled { get; private set; } = true;
    public string? Error { get; private set; }

    public LocalPreference(string? folder, string file, string label)
    {
        this.label = label;
        if (folder == null) return;
        path = Path.Combine(folder, file);
        try { Enabled = JsonSerializer.Deserialize<bool>(File.ReadAllBytes(path)); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Enabled = false;
            Error = $"无法读取 {label}偏好，已关闭。";
        }
    }

    public void Choose(bool enabled)
    {
        Enabled = enabled;
        Error = null;
        if (path == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(enabled));
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"无法保存 {label}偏好，仅本次运行有效。";
        }
    }
}

internal sealed class ExtractionPreference(string? folder) : LocalPreference(folder, "extraction.json", "AI 提取");

internal sealed partial class FollowSession(Func<VideoWindow, CancellationToken, Task<string>>? read = null,
    string? dataFolder = null, Func<VideoWindow, CancellationToken, Task<CaptionFrame>>? readFrame = null)
{
    private CancellationTokenSource? monitor;
    private int manualFrame;
    public CaptionHistory History { get; } = new();
    public LearningSession Learning { get; } = new();
    public ExtractionPreference Extraction { get; } = new(dataFolder);
    private readonly LocalPreference stills = new(dataFolder, "saveCaptionStills.json", "台词画面");
    private CancellationTokenSource stillLifetime = new();
    public bool SaveStills => stills.Enabled;
    public string? StillError => stills.Error;
    private CancellationToken? StillToken => SaveStills ? stillLifetime.Token : null;

    public void ChooseStills(bool enabled)
    {
        stills.Choose(enabled);
        if (enabled) return;
        stillLifetime.Cancel();
        stillLifetime.Dispose();
        stillLifetime = new();
        History.ClearStills();
    }
    public bool UseSystemOcr { get; set; }
    public VideoWindow? Target { get; private set; }
    public bool Live { get; private set; }
    public string Status { get; private set; } = "";
    public Task Completion { get; private set; } = Task.CompletedTask;
    public event Action? Changed;

    public async Task<CaptionFrame> ReadOnceAsync(VideoWindow target, CancellationToken token)
    {
        if (readFrame != null) return await readFrame(target, token);
        if (read != null) return new(await read(target, token));
        using var capture = new WindowCapture(target, UseSystemOcr);
        return await capture.ReadFrameAsync(token, saveStill: StillToken);
    }

    public void Start(VideoWindow target, ModelSettings? model = null)
    {
        Learning.Reset(read == null ? target.Validate : null);
        Stop();
        CancelSelection();
        ChangeSource(target);
        History.Clear();
        Target = target;
        Live = true;
        Status = "正在识别字幕…";
        // Sample the preference and model only at the start of a new, empty session.
        if (Extraction.Enabled && model is { AllowText: true }) Learning.Enable(model, null);
        Observe();
        Changed?.Invoke();
    }

    public void Stop(string? reason = null)
    {
        if (!Live) return;
        Live = false;
        CancelSelection();
        if (!IndependentMask || reason != null)
        {
            if (MaskTarget != null) StopMask(forget: true);
            else Observe();
        }
        else if (ManualBox != null && texture != null) Observe();
        History.Record("", DateTimeOffset.Now);
        Status = reason ?? "已停止跟看";
        if (reason == null) Learning.Finish();
        else Learning.Disable(interrupted: true);
        Changed?.Invoke();
    }

    public Caption? RecordStudy(VideoWindow target, string text, CaptionStill? still = null)
    {
        if (!Live || Target != target || Learning.Paused || !text.Any(char.IsLetterOrDigit)) return null;
        manualFrame++;
        Record(text, "跟看中", available: true, still);
        return History.Current;
    }

    private void Record(string text, string status, bool available, CaptionStill? still)
    {
        var previous = History.Current;
        int count = History.Lines.Count;
        var tail = History.Lines.LastOrDefault();
        var before = tail?.Text;
        History.Record(text, DateTimeOffset.Now, revised => Learning.Observe(revised, fullyObserved: false),
            SaveStills ? still : null);
        if (available)
        {
            if (tail != null && (tail == History.Current || tail.Text != before))
                Learning.Observe(tail, fullyObserved: tail.Text == text.Trim());
            for (int i = count; i < History.Lines.Count; i++) Learning.Observe(History.Lines[i]);
            if (History.Current == null) Learning.Observe(null);
        }
        else
        {
            History.BreakStream();
            Learning.Pause();
        }
        if (previous == History.Current && before == tail?.Text && Status == status) return;
        Status = status;
        Changed?.Invoke();
    }

    private void Observe()
    {
        monitor?.Cancel();
        monitor = null;
        if (!Live && ManualBox != null && texture != null) return;
        if ((Live ? Target : MaskTarget) is not { } target) return;
        monitor = new CancellationTokenSource();
        Completion = PollAsync(target, monitor, Completion);
    }

    private async Task PollAsync(VideoWindow target, CancellationTokenSource owner, Task draining)
    {
        var token = owner.Token;
        try
        {
            // Wait for a cancelled capture to release its frame even on a rapid restart.
            await Task.Yield();
            await draining;
            using var capture = new WindowCapture(target, UseSystemOcr);
            int failures = 0;
            while (!token.IsCancellationRequested)
            {
                int startedAt = manualFrame;
                long started = Stopwatch.GetTimestamp();
                bool following = Live;
                string text = "", status;
                bool available = false;
                CaptionStill? still = null;
                try
                {
                    bool fixedSnapshot = ManualBox != null && texture == null;
                    bool mask = MaskTarget != null && (ManualBox == null || fixedSnapshot);
                    var bounds = mask ? MaskOverlay.Bounds(target) : default;
                    var dispatcher = mask && following && !fixedSnapshot ? Dispatcher.CurrentDispatcher : null;
                    bool displayed = false;
                    Task Publish(CaptionFrame tracked)
                    {
                        return dispatcher!.InvokeAsync(() =>
                        {
                            if (owner != monitor || token.IsCancellationRequested) return;
                            PresentMask(bounds, tracked);
                            displayed = true;
                        }, DispatcherPriority.Render, token).Task;
                    }
                    var frame = readFrame != null ? await readFrame(target, token) :
                        read != null ? new CaptionFrame(await read(target, token)) :
                        await capture.ReadFrameAsync(token, mask, following, ManualBox, Hint(started),
                            dispatcher == null ? null : Publish, following ? StillToken : null);
                    token.ThrowIfCancellationRequested();
                    if (mask && frame.Fresh && !displayed) PresentMask(bounds, frame);
                    if (!Live && fixedSnapshot) return;
                    text = frame.Text;
                    still = frame.Still;
                    available = true;
                    failures = 0;
                    status = text.Length == 0 ? "等待英文字幕…" : "跟看中";
                }
                catch (TargetUnavailableException ex)
                {
                    if (owner != monitor) return;
                    if (!ex.Hidden || ManualBox == null) StopMask(ex.Message);
                    else if (!Live) return;
                    if (ex.Closed) { Stop("视频窗口已关闭"); return; }
                    status = ex.Message;
                }
                catch (Exception ex) when (ex is COMException or Win32Exception or InvalidOperationException
                    or NotSupportedException or UnauthorizedAccessException or ArgumentException or TimeoutException
                    or OperationCanceledException)
                {
                    if (owner != monitor) return;
                    if (++failures >= 3 || ex is NotSupportedException or UnauthorizedAccessException || ex.HResult == unchecked((int)0x80070005))
                    {
                        Stop($"跟看已停止：{ex.Message}");
                        StopMask(ex.Message);
                        return;
                    }
                    if (ManualBox == null) ClearTile();
                    else if (!Live)
                    {
                        MaskFailed?.Invoke("未能生成马赛克，保留不透明遮挡。");
                        return;
                    }
                    status = "暂时无法取帧，正在重试…";
                }
                token.ThrowIfCancellationRequested();
                // Do not roll back a newer manual observation with an older in-flight poll.
                if (following && Live && (!available || startedAt == manualFrame)) Record(text, status, available, still);
                int delay = !available ? 1000 : MaskTarget == null || ManualBox != null ? 430 :
                    (int)Math.Max(20, 60 - Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                await Task.Delay(delay, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (monitor == owner) monitor = null;
            owner.Dispose();
        }
    }
}
