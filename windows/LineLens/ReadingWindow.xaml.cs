using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LineLens;

public partial class ReadingWindow : Window
{
    private readonly FollowWindow? follow;
    private bool ready;
    private bool resizeQueued;
    internal bool AllowMotion { get; set; } = true;
    private bool Animate => AllowMotion && SystemParameters.ClientAreaAnimation;

    internal ReadingWindow(VideoWindow target, FollowWindow? follow)
    {
        this.follow = follow;
        InitializeComponent();
        Surface.Background = Overlay.Surface;
        Explanation.UsePanelLayout();
        SourceInitialized += (_, _) =>
        {
            var area = Overlay.WorkArea(this, target.Handle);
            Left = area.Right - Width - 20;
            Top = area.Top + 24;
        };
        Loaded += (_, _) => ResizeCard();
        DpiChanged += (_, _) => QueueResize();
        if (follow != null)
        {
            follow.SizeChanged += FollowResized;
            follow.LocationChanged += FollowMoved;
            Closed += (_, _) =>
            {
                follow.SizeChanged -= FollowResized;
                follow.LocationChanged -= FollowMoved;
            };
        }
    }

    private void FollowResized(object sender, SizeChangedEventArgs e) => QueueResize();
    private void FollowMoved(object? sender, EventArgs e) => QueueResize();

    private void OpenMore(object sender, RoutedEventArgs e)
    {
        More.ContextMenu.PlacementTarget = More;
        More.ContextMenu.IsOpen = true;
    }

    private void MoveCard(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        DragMove();
        ResizeCard();
    }

    private void QueueResize()
    {
        if (resizeQueued) return;
        resizeQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            resizeQueued = false;
            ResizeCard();
        }, DispatcherPriority.Render);
    }

    internal static double ReadingHeight(double required, double available) =>
        Math.Min(Math.Ceiling(Math.Max(260, required)), Math.Min(760, Math.Floor(available * .78)));

    internal double FitContent(double width, double availableHeight)
    {
        var pad = Surface.Padding;
        var border = Surface.BorderThickness;
        var gap = ContentArea.Margin;
        var constraint = new Size(width - pad.Left - pad.Right - border.Left - border.Right, double.PositiveInfinity);
        // The scroll viewport is a result of sizing, never an input to the next frame.
        double Measure(FrameworkElement block)
        {
            block.Measure(constraint);
            return block.DesiredSize.Height;
        }
        double pinned = pad.Top + pad.Bottom + border.Top + border.Bottom + gap.Top + gap.Bottom +
            Measure(Header) + Measure(Explanation.Overview) + Measure(Activity) + Measure(Footer);
        double height = ReadingHeight(pinned + Measure(Explanation.Sections), availableHeight);
        Explanation.PinOverview(ReadingHeight(double.PositiveInfinity, availableHeight) - pinned >= 80);
        return height;
    }

    private void ResizeCard()
    {
        if (!IsVisible) return;
        UpdateLayout();
        var area = Overlay.WorkArea(this);
        double width = Math.Min(388, area.Width - 16);
        var height = ready ? FitContent(width, area.Height - 16) : Cancel.IsVisible ? 180 : 216;
        var frame = Overlay.Frame(this, width, height);
        Width = frame.Width;
        Left = frame.Left;
        Top = frame.Top;
        Height = frame.Height;
        if (follow is not { IsVisible: true }) return;
        var other = new Rect(follow.Left, follow.Top, follow.Width, follow.Height);
        if (!other.IntersectsWith(frame)) return;
        const double gap = 12;
        if (other.Left - gap - Width >= area.Left + 8) Left = other.Left - gap - Width;
        else if (other.Right + gap + Width <= area.Right - 8) Left = other.Right + gap;
        else if (other.Bottom + gap + Height <= area.Bottom - 8) Top = other.Bottom + gap;
        else if (other.Top - gap - Height >= area.Top + 8) Top = other.Top - gap - Height;
        else if (area.Width >= other.Width + Width + gap + 16)
        {
            follow.Left = area.Right - other.Width - 8;
            Left = follow.Left - gap - Width;
        }
    }

    internal void Update(string line, string message, bool error, bool busy, bool canLookup, bool canCopy,
        bool canRestore, bool hasPrevious, bool word)
    {
        Original.Text = line.Length == 0 ? "等待画面中的英文字幕" : line;
        Title = word ? "LineLens · 本句词义" : "LineLens · 随看精读";
        Activity.Text = message;
        Activity.Visibility = busy || error || !canCopy || message.StartsWith("已复制") ? Visibility.Visible : Visibility.Collapsed;
        Activity.Foreground = (Brush)FindResource(error ? "Amber" : "Secondary");
        Previous.Visibility = hasPrevious ? Visibility.Visible : Visibility.Collapsed;
        Cancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Back.Visibility = canRestore ? Visibility.Visible : Visibility.Collapsed;
        Retry.Visibility = !busy && !canCopy && line.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        Lookup.IsEnabled = canLookup && !busy;
        Copy.Visibility = canCopy ? Visibility.Visible : Visibility.Collapsed;
        QueueResize();
    }

    internal void ShowAnswer(bool show)
    {
        if (ready == show) return;
        ready = show;
        Original.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        Explanation.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        QueueResize();
        if (show) Overlay.Slide(Explanation, entering: true, Animate, milliseconds: 240);
    }
}
