using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace LineLens;

public partial class StandbyWindow : Window
{
    internal StandbyWindow()
    {
        InitializeComponent();
        Surface.Background = Overlay.Surface;
        SourceInitialized += (_, _) => ((HwndSource)PresentationSource.FromVisual(this)).AddHook(Overlay.KeepVideoActive);
        Loaded += (_, _) =>
        {
            var area = Overlay.WorkArea(this);
            Left = area.Right - ActualWidth - 20;
            Top = area.Top + 24;
        };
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
