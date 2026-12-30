using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LineLens;

internal sealed class MaskOverlay : Window
{
    private readonly Image image = new() { Stretch = Stretch.Fill };

    internal MaskOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = ShowInTaskbar = Focusable = false;
        Background = Brushes.Transparent;
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        Content = image;
        SourceInitialized += (_, _) =>
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            const int extended = -20, transparent = 0x20, noActivate = 0x08000000, toolWindow = 0x80;
            int style = GetWindowLong(source.Handle, extended);
            if (SetWindowLong(source.Handle, extended, style | transparent | noActivate | toolWindow) == 0 &&
                Marshal.GetLastWin32Error() != 0) throw new Win32Exception();
            source.AddHook(Overlay.KeepVideoActive);
        };
    }

    internal void Display(VideoWindow target, Rect frame, MaskTile tile)
    {
        image.Source = tile.Pixels;
        var bounds = SubtitleMask.Map(tile.Box, frame);
        var handle = new WindowInteropHelper(this).EnsureHandle();
        if (!IsVisible) Show();
        // WGC captures the selected HWND only. Keep this separate layered HWND just
        // above that window, not above other applications or the follow panel.
        var previous = GetWindow(target.Handle, 3); // GW_HWNDPREV
        int left = (int)Math.Floor(bounds.Left), top = (int)Math.Floor(bounds.Top);
        if (!SetWindowPos(handle, previous, left, top, (int)Math.Ceiling(bounds.Right) - left,
            (int)Math.Ceiling(bounds.Bottom) - top, previous == handle ? 0x14 : 0x10))
            throw new Win32Exception();
    }

    internal void Clear()
    {
        Hide();
        image.Source = null;
    }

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
            picker.Close();
            apply(box);
        };
        picker.KeyDown += (_, e) => { if (e.Key == Key.Escape) picker.Close(); };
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
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(nint hwnd, int index, int value);
}
