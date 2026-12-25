using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LineLens;

internal static class Overlay
{
    public static Rect WorkArea(Window window, nint target = 0)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource source) return SystemParameters.WorkArea;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(target == 0 ? source.Handle : target, 2), ref info)) return SystemParameters.WorkArea;
        var fromPixels = source.CompositionTarget.TransformFromDevice;
        return new Rect(fromPixels.Transform(new Point(info.Work.Left, info.Work.Top)),
            fromPixels.Transform(new Point(info.Work.Right, info.Work.Bottom)));
    }

    public static void Fit(Window window, double width, double height)
    {
        var area = WorkArea(window);
        area.Inflate(-8, -8);
        window.Width = Math.Min(width, area.Width);
        window.Height = Math.Min(height, area.Height);
        window.Left = Math.Clamp(window.Left, area.Left, Math.Max(area.Left, area.Right - window.Width));
        window.Top = Math.Clamp(window.Top, area.Top, Math.Max(area.Top, area.Bottom - window.Height));
    }

    public static void Slide(UIElement element, bool entering, int milliseconds = 320)
    {
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var offset = new TranslateTransform();
        element.RenderTransform = offset;
        element.Opacity = entering ? 1 : 0;
        DoubleAnimation Tween(double from, double to) => new(from, to, duration)
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop
        };
        bool animate = SystemParameters.ClientAreaAnimation;
        element.BeginAnimation(UIElement.OpacityProperty, animate ? Tween(1 - element.Opacity, element.Opacity) : null);
        if (animate) offset.BeginAnimation(TranslateTransform.YProperty, entering ? Tween(18, 0) : Tween(0, -24));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Bounds Monitor, Work;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
