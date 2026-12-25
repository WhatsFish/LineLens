using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LineLens;

public partial class ReadingWindow : Window
{
    private readonly FollowWindow? follow;
    private bool ready;
    private double targetHeight;
    internal bool AllowMotion { get; set; } = true;
    private bool Animate => AllowMotion && SystemParameters.ClientAreaAnimation;

    internal ReadingWindow(VideoWindow target, FollowWindow? follow)
    {
        this.follow = follow;
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            var area = Overlay.WorkArea(this, target.Handle);
            Left = area.Right - Width - 20;
            Top = area.Top + 24;
        };
        Loaded += (_, _) => ResizeCard();
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(ResizeCard);
        if (follow != null)
        {
            follow.SizeChanged += FollowResized;
            Closed += (_, _) => follow.SizeChanged -= FollowResized;
        }
    }

    private void FollowResized(object sender, SizeChangedEventArgs e) => ResizeCard();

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

    private void ResizeCard()
    {
        if (!IsVisible) return;
        var frame = Overlay.Frame(this, 388, ready ? 376 : Cancel.IsVisible ? 180 : 216);
        Width = frame.Width;
        Left = frame.Left;
        Top = frame.Top;
        if (targetHeight != frame.Height || !Animate)
        {
            // Restart from the live height, not the previous destination, on a rapid selection.
            double from = ActualHeight;
            bool animate = Animate && targetHeight > 0 && Math.Abs(from - frame.Height) >= 1 &&
                from <= Overlay.WorkArea(this).Bottom - Top - 8;
            targetHeight = frame.Height;
            if (animate)
            {
                // Native WM_SIZE messages can update the base Height during the animation.
                var resize = Overlay.Tween(from, targetHeight, 240);
                resize.FillBehavior = FillBehavior.HoldEnd;
                resize.Completed += (_, _) => FinishResize();
                BeginAnimation(HeightProperty, resize);
            }
            else FinishResize();
        }
        if (follow is not { IsVisible: true }) return;
        var area = Overlay.WorkArea(this);
        var other = new Rect(follow.Left, follow.Top, follow.Width, follow.Height);
        if (!other.IntersectsWith(frame)) return;
        const double gap = 12;
        if (other.Left - gap - Width >= area.Left + 8) Left = other.Left - gap - Width;
        else if (other.Right + gap + Width <= area.Right - 8) Left = other.Right + gap;
        else if (other.Bottom + gap + targetHeight <= area.Bottom - 8) Top = other.Bottom + gap;
        else if (other.Top - gap - targetHeight >= area.Top + 8) Top = other.Top - gap - targetHeight;
        else if (area.Width >= other.Width + Width + gap + 16)
        {
            follow.Left = area.Right - other.Width - 8;
            Left = follow.Left - gap - Width;
        }
    }

    private void FinishResize()
    {
        Height = targetHeight;
        BeginAnimation(HeightProperty, null);
    }

    internal void Update(string line, string message, bool error, bool busy, bool canLookup, bool canCopy,
        bool canRestore, bool hasPrevious, bool word)
    {
        Original.Text = line.Length == 0 ? "等待画面中的英文字幕" : line;
        TitleLabel.Text = word ? "本句词义" : "台词精读";
        TitleLabel.ToolTip = line;
        Activity.Text = message;
        Activity.Foreground = (Brush)FindResource(error ? "Amber" : "Secondary");
        Previous.Visibility = hasPrevious ? Visibility.Visible : Visibility.Collapsed;
        Cancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Back.Visibility = canRestore ? Visibility.Visible : Visibility.Collapsed;
        Retry.Visibility = !busy && !canCopy && line.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        Lookup.IsEnabled = canLookup && !busy;
        Copy.Visibility = canCopy ? Visibility.Visible : Visibility.Collapsed;
        ResizeCard();
    }

    internal void ShowAnswer(bool show)
    {
        if (ready == show) return;
        ready = show;
        Original.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        Explanation.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ResizeCard();
        if (show) Overlay.Slide(Explanation, entering: true, Animate, milliseconds: 240);
    }
}
