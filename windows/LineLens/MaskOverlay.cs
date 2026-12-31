using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LineLens;

internal sealed class MaskOverlay : IDisposable
{
    private const int Extended = -20, Topmost = 8;
    private const int NoActivate = 0x10, NoZOrder = 4, Show = 0x40;
    private Rect lastBounds;
    private MaskTile? lastTile;
    internal nint Handle { get; }
    internal bool IsVisible => IsWindowVisible(Handle);
    internal event Action? Hidden;

    internal MaskOverlay()
    {
        const int layered = 0x80000, transparent = 0x20, noActivate = 0x08000000, toolWindow = 0x80;
        Handle = CreateWindowEx(layered | transparent | noActivate | toolWindow, "STATIC", "", 0x80000000,
            0, 0, 0, 0, 0, 0, 0, 0);
        if (Handle == 0) throw new Win32Exception();
    }

    internal void Display(VideoWindow target, Rect frame, MaskTile tile) => Place(target, frame, tile.Box, tile, false);

    internal void Pin(VideoWindow target, Rect frame, Rect box, MaskTile? tile, nint foreground) =>
        Place(target, frame, box, tile, foreground == target.Handle);

    private void Place(VideoWindow target, Rect frame, Rect box, MaskTile? tile, bool foreground)
    {
        var bounds = SubtitleMask.Map(box, frame);
        if (bounds != lastBounds || tile != lastTile)
        {
            Paint(bounds, tile);
            lastBounds = bounds;
            lastTile = tile;
        }
        bool floating = (GetWindowLong(Handle, Extended) & Topmost) != 0;
        bool pin = foreground && Unobstructed(target.Handle, bounds);
        if (floating && !pin && !SetWindowPos(Handle, -2, 0, 0, 0, 0, NoActivate | 3))
            throw new Win32Exception();
        var previous = pin ? -1 : GetWindow(target.Handle, 3); // GW_HWNDPREV
        bool placed = pin ? floating : previous == Handle;
        if (placed && IsVisible) return;
        if (!pin && !placed && previous != 0 && (GetWindowLong(previous, Extended) & Topmost) != 0 &&
            (GetWindowLong(target.Handle, Extended) & Topmost) == 0) previous = 0;
        if (!SetWindowPos(Handle, previous, 0, 0, 0, 0, NoActivate | Show | 3 | (placed ? NoZOrder : 0)))
            throw new Win32Exception();
    }

    private bool Unobstructed(nint target, Rect bounds)
    {
        var other = GetWindow(target, 3);
        for (int i = 0; other != 0 && i < 256; i++, other = GetWindow(other, 3))
        {
            if (other == Handle || !IsWindowVisible(other) || IsIconic(other)) continue;
            if (DwmGetWindowAttribute(other, 9, out var r, Marshal.SizeOf<NativeRect>()) != 0) return false;
            if (r.Left < bounds.Right && r.Right > bounds.Left && r.Top < bounds.Bottom && r.Bottom > bounds.Top)
                return false;
        }
        return other == 0;
    }

    // Submit position, size and opaque pixels together. Resizing a transparent WPF
    // window can otherwise expose a strip for a layout/render cycle on every new line.
    private void Paint(Rect bounds, MaskTile? tile)
    {
        var origin = new NativePoint((int)Math.Floor(bounds.Left), (int)Math.Floor(bounds.Top));
        var size = new NativePoint((int)Math.Ceiling(bounds.Right) - origin.X, (int)Math.Ceiling(bounds.Bottom) - origin.Y);
        int width = tile?.Pixels.PixelWidth ?? 1, height = tile?.Pixels.PixelHeight ?? 1;
        var pixels = new byte[width * height * 4];
        tile?.Pixels.CopyPixels(pixels, width * 4, 0);
        var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };
        var dc = CreateCompatibleDC(0);
        if (dc == 0) throw new Win32Exception();
        nint bitmap = 0, prior = 0;
        try
        {
            var output = info;
            output.Width = size.X;
            output.Height = -size.Y;
            bitmap = CreateDIBSection(dc, ref output, 0, out _, 0, 0);
            if (bitmap == 0) throw new Win32Exception();
            prior = SelectObject(dc, bitmap);
            if (prior == 0 || StretchDIBits(dc, 0, 0, size.X, size.Y, 0, 0, width, height, pixels,
                ref info, 0, 0x00CC0020) == 0) throw new Win32Exception();
            var zero = new NativePoint();
            if (!UpdateLayeredWindow(Handle, 0, ref origin, ref size, dc, ref zero, 0, 0, 4))
                throw new Win32Exception();
        }
        finally
        {
            if (prior != 0) SelectObject(dc, prior);
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    internal void Clear()
    {
        if (IsVisible)
        {
            ShowWindow(Handle, 0);
            Hidden?.Invoke();
        }
        lastTile = null;
        lastBounds = Rect.Empty;
    }

    public void Dispose() => DestroyWindow(Handle);

    internal static Rect Bounds(VideoWindow target)
    {
        target.Validate();
        // DWM extended bounds exclude invisible resize borders and use physical screen pixels.
        Marshal.ThrowExceptionForHR(DwmGetWindowAttribute(target.Handle, 9, out var box, Marshal.SizeOf<NativeRect>()));
        if (box.Right <= box.Left || box.Bottom <= box.Top) throw new TargetUnavailableException("视频窗口不可见。");
        return new Rect(box.Left, box.Top, box.Right - box.Left, box.Bottom - box.Top);
    }

    internal static Window SelectArea(Rect bounds, Action<Rect> apply)
    {
        var canvas = new Canvas { Background = new SolidColorBrush(Color.FromArgb(55, 0, 0, 0)), Cursor = Cursors.Cross };
        var selection = new Border { BorderBrush = Brushes.Turquoise, BorderThickness = new Thickness(2) };
        canvas.Children.Add(selection);
        canvas.Children.Add(new TextBlock { Text = "拖动框选中文字幕区域，松开应用 · Esc 取消", Margin = new Thickness(12),
            Padding = new Thickness(9), Background = Brushes.Black, Foreground = Brushes.White });
        var picker = new Window
        {
            Title = "框选中文字幕", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, Topmost = true, Content = canvas
        };
        picker.SourceInitialized += (_, _) =>
        {
            if (!SetWindowPos(new WindowInteropHelper(picker).Handle, 0, (int)bounds.X, (int)bounds.Y,
                (int)bounds.Width, (int)bounds.Height, 0)) throw new Win32Exception();
        };
        Point? start = null;
        canvas.MouseLeftButtonDown += (_, e) => { start = e.GetPosition(canvas); canvas.CaptureMouse(); };
        canvas.MouseMove += (_, e) =>
        {
            if (start is not { } first) return;
            var box = new Rect(first, e.GetPosition(canvas));
            Canvas.SetLeft(selection, box.Left);
            Canvas.SetTop(selection, box.Top);
            selection.Width = box.Width;
            selection.Height = box.Height;
        };
        canvas.MouseLeftButtonUp += (_, e) =>
        {
            canvas.ReleaseMouseCapture();
            if (start is not { } first) return;
            start = null;
            if (SubtitleMask.Selection(first, e.GetPosition(canvas), canvas.RenderSize) is not { } box) return;
            apply(box);
            if (picker.IsVisible) picker.Close();
        };
        picker.KeyDown += (_, e) => { if (e.Key == Key.Escape) picker.Close(); };
        picker.MouseRightButtonDown += (_, _) => picker.Close();
        picker.Deactivated += (_, _) => picker.Dispatcher.InvokeAsync(() =>
        {
            if (picker.IsVisible && !picker.IsActive) picker.Close();
        });
        return picker;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out NativeRect value, int size);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, int flags);
    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, int command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint(int x, int y) { public int X = x, Y = y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public ushort Planes, Bits;
        public int Compression, ImageSize, XResolution, YResolution, Colors, Important;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(int ex, string type, string name, uint style, int x, int y,
        int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint dst, ref NativePoint origin, ref NativePoint size,
        nint src, ref NativePoint start, uint key, nint blend, int flags);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, int usage, out nint bits, nint section, int offset);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int StretchDIBits(nint dc, int x, int y, int w, int h, int sx, int sy, int sw, int sh,
        byte[] data, ref BitmapInfo info, int usage, int rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
}
