using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace LineLens;

public partial class ReadingWindow : Window
{
    private readonly FollowWindow? follow;
    private bool ready;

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

    private void MoveCard(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        DragMove();
        ResizeCard();
    }

    private void ResizeCard()
    {
        if (!IsVisible) return;
        Overlay.Fit(this, 388, ready ? 376 : Cancel.IsVisible ? 180 : 216);
        if (follow is not { IsVisible: true }) return;
        var area = Overlay.WorkArea(this);
        var other = new Rect(follow.Left, follow.Top, follow.Width, follow.Height);
        if (!other.IntersectsWith(new Rect(Left, Top, Width, Height))) return;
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
        TitleLabel.Text = word ? "本句词义" : "台词精读";
        TitleLabel.ToolTip = line;
        Activity.Text = message;
        Activity.Foreground = (Brush)FindResource(error ? "Amber" : "Secondary");
        Previous.Visibility = hasPrevious ? Visibility.Visible : Visibility.Collapsed;
        Cancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Back.Visibility = canRestore ? Visibility.Visible : Visibility.Collapsed;
        Retry.Visibility = !busy && !canCopy && line.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        Lookup.Visibility = canLookup && !busy ? Visibility.Visible : Visibility.Collapsed;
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
        if (show) Overlay.Slide(Explanation, entering: true, milliseconds: 240);
    }
}
