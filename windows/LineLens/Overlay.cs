using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Windows.UI.ViewManagement;

namespace LineLens;

internal static class Overlay
{
    internal static Brush Surface => new SolidColorBrush(Color.FromArgb(
        SystemParameters.HighContrast || !new UISettings().AdvancedEffectsEnabled ? (byte)255 : (byte)224,
        33, 40, 51));

    internal static nint KeepVideoActive(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int wmMouseActivate = 0x21, maNoActivate = 3;
        if (message != wmMouseActivate) return 0;
        handled = true;
        return maNoActivate;
    }

    public static Rect WorkArea(Window window, nint target = 0)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource source) return SystemParameters.WorkArea;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(target == 0 ? source.Handle : target, 2), ref info)) return SystemParameters.WorkArea;
        var fromPixels = source.CompositionTarget.TransformFromDevice;
        return new Rect(fromPixels.Transform(new Point(info.Work.Left, info.Work.Top)),
            fromPixels.Transform(new Point(info.Work.Right, info.Work.Bottom)));
    }

    public static Rect Frame(Window window, double width, double height)
    {
        var area = WorkArea(window);
        area.Inflate(-8, -8);
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        double left = Math.Clamp(window.Left, area.Left, Math.Max(area.Left, area.Right - width));
        double top = Math.Clamp(window.Top, area.Top, Math.Max(area.Top, area.Bottom - height));
        return new Rect(left, top, width, height);
    }

    public static DoubleAnimation Tween(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop
        };

    public static void Slide(UIElement element, bool entering, bool animate, int milliseconds = 320)
    {
        var offset = new TranslateTransform();
        element.RenderTransform = offset;
        element.Opacity = entering ? 1 : 0;
        element.BeginAnimation(UIElement.OpacityProperty, animate ? Tween(1 - element.Opacity, element.Opacity, milliseconds) : null);
        if (animate) offset.BeginAnimation(TranslateTransform.YProperty,
            entering ? Tween(18, 0, milliseconds) : Tween(0, -24, milliseconds));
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
