using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LineLens;

public partial class ReadingWindow : Window
{
    private readonly FollowWindow? follow;
    private bool ready;
    private bool resizeQueued;
    private readonly TranslateTransform sweep = new();
    internal bool AllowMotion
    {
        get;
        set { field = value; UpdateMotion(); }
    } = true;
    private bool Animate => AllowMotion && SystemParameters.ClientAreaAnimation;

    internal ReadingWindow(VideoWindow target, FollowWindow? follow)
    {
        this.follow = follow;
        InitializeComponent();
        Surface.Background = Overlay.Surface;
        foreach (int height in new[] { 8, 15, 22, 15, 8 })
            Wave.Children.Add(new Border
            {
                Width = 3, Height = height, Margin = new Thickness(1.25, 0, 1.25, 0),
                CornerRadius = new CornerRadius(1.5), Background = (Brush)FindResource("Mint"),
                RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform()
            });
        Shimmer.Background = Shimmer.Background.Clone();
        Shimmer.Background.RelativeTransform = sweep;
        Wave.IsVisibleChanged += (_, _) =>
        {
            if (Wave.IsVisible) SystemParameters.StaticPropertyChanged += MotionChanged;
            else SystemParameters.StaticPropertyChanged -= MotionChanged;
            UpdateMotion();
        };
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

    private void MotionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation)) UpdateMotion();
    }

    private void UpdateMotion()
    {
        bool moving = Wave.IsVisible && Animate;
        if (moving == sweep.HasAnimatedProperties) return;
        for (int i = 0; i < Wave.Children.Count; i++)
        {
            var scale = (ScaleTransform)Wave.Children[i].RenderTransform;
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, moving
                ? new DoubleAnimation(1, .35, TimeSpan.FromMilliseconds(550))
                {
                    BeginTime = TimeSpan.FromMilliseconds(110 * i), AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                } : null);
        }
        sweep.BeginAnimation(TranslateTransform.XProperty, moving
            ? new DoubleAnimation(-.775, .775, TimeSpan.FromSeconds(1.9)) { RepeatBehavior = RepeatBehavior.Forever }
            : null);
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

    internal bool Local { get; set; }
    internal static double ReadingHeight(double required, double available, bool local = false) =>
        Math.Min(Math.Ceiling(Math.Max(local ? 110 : 260, required)), Math.Min(760, Math.Floor(available * .78)));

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
            Measure(Header) + Measure(Explanation.Overview) + Measure(StatusArea) + Measure(Footer);
        double height = ReadingHeight(pinned + Measure(Explanation.Sections), availableHeight, Local);
        Explanation.PinOverview(ReadingHeight(double.PositiveInfinity, availableHeight) - pinned >= 80);
        return height;
    }

    private void ResizeCard()
    {
        if (!IsVisible) return;
        UpdateLayout();
        var area = Overlay.WorkArea(this);
        double width = Math.Min(388, area.Width - 16);
        double height;
        if (ready) height = FitContent(width, area.Height - 16);
        else if (Paste.IsVisible || Permission.IsVisible)
        {
            Surface.Measure(new Size(width, double.PositiveInfinity));
            height = Math.Min(Math.Ceiling(Surface.DesiredSize.Height), area.Height - 16);
        }
        else height = Cancel.IsVisible ? 244 : 216;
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
        Full.Header = Local ? "在主页查看" : "查看原句与完整精读";
        More.ToolTip = Local ? "指定查词、在主页查看" : "指定查词、原句与完整精读";
        Activity.Text = message;
        bool empty = !busy && !ready && line.Length == 0;
        Paste.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ContentArea.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        Activity.MaxHeight = empty ? Math.Max(80, SystemParameters.WorkArea.Height / 2) : 40;
        StatusArea.Visibility = busy || error || (!canCopy && !Local) || message.StartsWith("已复制") ? Visibility.Visible : Visibility.Collapsed;
        Activity.Foreground = (Brush)FindResource(error ? "Amber" : busy ? "Ink" : "Secondary");
        Previous.Visibility = hasPrevious ? Visibility.Visible : Visibility.Collapsed;
        Wave.Visibility = Track.Visibility = Cancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Placeholder.Visibility = !busy || ready ? Visibility.Collapsed : line.Length == 0 ? Visibility.Hidden : Visibility.Visible;
        Back.Visibility = canRestore ? Visibility.Visible : Visibility.Collapsed;
        bool asking = Permission.Visibility == Visibility.Visible;
        ProgressRow.Visibility = asking && !error ? Visibility.Collapsed : Visibility.Visible;
        Original.MaxHeight = asking ? 88 : double.PositiveInfinity;
        Retry.Visibility = !Local && !asking && !busy && !canCopy && line.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        Lookup.IsEnabled = canLookup && !busy;
        OpenBook.Visibility = Local ? Visibility.Visible : Visibility.Collapsed;
        CopyLocal.Visibility = Local && canCopy ? Visibility.Visible : Visibility.Collapsed;
        Copy.Visibility = !Local && canCopy ? Visibility.Visible : Visibility.Collapsed;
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
