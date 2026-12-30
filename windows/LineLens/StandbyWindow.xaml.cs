using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace LineLens;

public partial class StandbyWindow : Window
{
    private readonly ToolTip notice = new();
    private readonly DispatcherTimer timeout = new() { Interval = TimeSpan.FromSeconds(3) };

    internal StandbyWindow()
    {
        InitializeComponent();
        Surface.Background = Overlay.Surface;
        SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(this);
            // Native activation can precede WPF's PreviewMouseDown even with the mouse hook.
            const int gwlExStyle = -20, wsExNoActivate = 0x08000000;
            int style = GetWindowLong(source.Handle, gwlExStyle);
            if (style == 0 && Marshal.GetLastWin32Error() != 0)
                System.Diagnostics.Trace.WriteLine($"Read standby style: {Marshal.GetLastWin32Error()}");
            else if (SetWindowLong(source.Handle, gwlExStyle, style | wsExNoActivate) == 0 && Marshal.GetLastWin32Error() != 0)
                System.Diagnostics.Trace.WriteLine($"Set standby style: {Marshal.GetLastWin32Error()}");
            source.AddHook(Overlay.KeepVideoActive);
        };
        // ButtonBase calls Focus on mouse down even after WM_MOUSEACTIVATE returned MA_NOACTIVATE.
        PreviewGotKeyboardFocus += (_, e) =>
        {
            if (Mouse.LeftButton == MouseButtonState.Pressed) e.Handled = true;
        };
        notice.PlacementTarget = this;
        timeout.Tick += (_, _) => ClearNotice();
        IsVisibleChanged += (_, _) => ClearNotice();
        Loaded += (_, _) =>
        {
            var area = Overlay.WorkArea(this);
            Left = area.Right - ActualWidth - 20;
            Top = area.Top + 24;
        };
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(nint hwnd, int index, int value);

    internal void ShowNotice(string message)
    {
        notice.Content = message;
        notice.IsOpen = true;
        timeout.Stop();
        timeout.Start();
    }

    private void ClearNotice()
    {
        timeout.Stop();
        notice.IsOpen = false;
    }

    private void Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        DragMove();
        var frame = Overlay.Frame(this, ActualWidth, ActualHeight);
        Left = frame.Left;
        Top = frame.Top;
    }
}
