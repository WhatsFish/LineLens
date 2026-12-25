using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LineLens;

public partial class FollowWindow : Window
{
    private readonly FollowSession session;
    private readonly Action<Caption> study;
    private readonly Func<ModelSettings?> settings;
    private readonly Action<string> writeNotes;
    private readonly ObservableCollection<Caption> past = [];
    private Caption? displayed;
    private bool readingHistory;
    private bool reviewing;
    private bool wasLive;
    internal bool AllowMotion { get; set; } = true;

    internal FollowWindow(FollowSession session, Action<Caption> study, Func<ModelSettings?> settings, Action<string> writeNotes)
    {
        this.session = session;
        this.study = study;
        this.settings = settings;
        this.writeNotes = writeNotes;
        InitializeComponent();
        Left = Math.Max(SystemParameters.WorkArea.Left, SystemParameters.WorkArea.Right - Width - 16);
        Top = SystemParameters.WorkArea.Top + 16;
        HistoryList.ItemsSource = past;
        SourceInitialized += (_, _) => ((HwndSource)PresentationSource.FromVisual(this)).AddHook(KeepVideoActive);
        PreviewGotKeyboardFocus += (_, e) => e.Handled = true;
        Controls.SizeChanged += (_, _) => ResizePanel();
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(ResizePanel);
        session.Changed += Refresh;
        session.Learning.Changed += RefreshLearning;
        Closed += (_, _) =>
        {
            session.Changed -= Refresh;
            session.Learning.Changed -= RefreshLearning;
            session.Learning.Disable();
            session.Stop();
            HistoryList.ItemsSource = null;
        };
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) Close();
        };
        Refresh();
    }

    private static nint KeepVideoActive(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int wmMouseActivate = 0x21, maNoActivate = 3;
        if (message != wmMouseActivate) return 0;
        handled = true;
        return maNoActivate;
    }

    private void MovePanel(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        DragMove();
        ResizePanel();
    }

    private Brush ColorOf(string key) => (Brush)FindResource(key);

    private void Refresh()
    {
        Status.ToolTip = Status.Text = session.Status;
        SourceLabel.ToolTip = SourceLabel.Text = session.Target?.Title ?? "";
        Stop.Content = session.Live ? "停止跟看" : "收起";
        Stop.Foreground = ColorOf(session.Live ? "Amber" : "Ink");
        PanelSurface.Background = ColorOf(session.Live ? "LiveSurface" : "ReviewSurface");
        Dismiss.Visibility = LiveCard.Visibility = StudyCurrent.Visibility = session.Live ? Visibility.Visible : Visibility.Collapsed;
        var current = session.History.Current;
        bool changed = displayed != current;
        if (changed && IsVisible && session.Live)
        {
            Outgoing.Reading = CurrentLine.Reading;
            if (Outgoing.Reading == null) Outgoing.Text = "等待画面中的英文字幕";
            bool animate = AllowMotion && SystemParameters.ClientAreaAnimation;
            Overlay.Slide(Outgoing, entering: false, animate);
            Overlay.Slide(CurrentLine, entering: true, animate);
        }
        displayed = current;
        Indicator.Fill = ColorOf(!session.Live ? "Secondary" : current == null ? "Amber" : "Mint");
        LiveCard.IsEnabled = current != null;
        CurrentLine.ToolTip = current?.Text;
        CurrentLine.DataContext = current;
        if (current == null) CurrentLine.Text = "等待画面中的英文字幕";
        StudyCurrent.IsEnabled = current != null;
        if (session.Live && !wasLive)
        {
            past.Clear();
            readingHistory = reviewing = false;
            HistoryPanel.Visibility = Visibility.Visible;
        }
        SyncHistory();
        bool stopped = wasLive && !session.Live;
        if (stopped)
        {
            DismissConsent();
            reviewing = session.Learning.Used;
            SetExpanded(true);
        }
        if (wasLive != session.Live || !IsLoaded) RefreshLearning();
        else UpdateLabels();
        wasLive = session.Live;
    }

    private int HistoryCount => session.History.Lines.Count - (session.History.Current == null ? 0 : 1);

    private void SyncHistory()
    {
        if (readingHistory) return;
        int count = HistoryCount;
        while (past.Count > count) past.RemoveAt(0);
        while (past.Count < count) past.Insert(0, session.History.Lines[past.Count]);
    }

    private void UpdateLabels()
    {
        int count = HistoryCount;
        bool expanded = HistoryPanel.Visibility == Visibility.Visible;
        HistoryLabel.Text = $"历史 · {count}";
        Hint.Text = "点读及同窗热键会发送本句与最多 8 句前文";
        Hint.Visibility = session.Live ? Visibility.Visible : Visibility.Collapsed;
        HistoryList.Visibility = reviewing ? Visibility.Collapsed : Visibility.Visible;
        ReviewPane.Visibility = reviewing ? Visibility.Visible : Visibility.Collapsed;
        var learning = session.Learning;
        ReviewLabel.Text = session.Live ? $"重点 · {reviewCount}" : $"学习小结 · {reviewCount}";
        CopyReview.Visibility = !session.Live && reviewing && reviewCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        ReviewButton.Visibility = learning.Used ? Visibility.Visible : Visibility.Collapsed;
        ReviewButton.Tag = expanded && reviewing ? "Selected" : null;
        Expand.Tag = expanded && !reviewing ? "Selected" : null;
        Empty.Visibility = (reviewing ? ReviewList.Items.Count == 0 : count == 0) ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = !reviewing ? "之前的字幕会显示在这里。" : learning.Error != null ? "还没有确认的重点。"
            : learning.Enabled ? "提取到的重点会显示在这里。"
            : learning.End == ExtractionEnd.Cancelled ? "提取已取消，没有已完成的重点。"
            : learning.End == ExtractionEnd.Interrupted ? "提取已中断，没有已完成的重点。" : "本次暂无可复习的重点。";
    }

    internal void SetExpanded(bool expanded)
    {
        DismissConsent();
        if (!expanded) ResumeHistory();
        HistoryPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        UpdateLabels();
        ResizePanel();
    }

    private void ResizePanel()
    {
        var area = Overlay.WorkArea(this);
        MinWidth = Math.Min(356, area.Width - 16);
        var width = Math.Min(Width, area.Width - 16);
        Controls.Measure(new Size(width - 32, double.PositiveInfinity));
        double chrome = Controls.DesiredSize.Height + 26;
        bool open = HistoryPanel.Visibility == Visibility.Visible;
        double height = chrome + (open ? (session.Live ? 208 : 356) : 0);
        MinHeight = Math.Min(area.Height - 16, chrome + (open ? 168 : 0));
        var frame = Overlay.Frame(this, width, height);
        Width = frame.Width;
        Height = frame.Height;
        Left = frame.Left;
        Top = frame.Top;
    }

    private void StopOrClose(object sender, RoutedEventArgs e)
    {
        if (session.Live) session.Stop();
        else if (!session.Learning.Enabled) Close();
    }

    private void ClosePanel(object sender, RoutedEventArgs e) => Close();

    private void ToggleHistory(object sender, RoutedEventArgs e)
    {
        bool expand = reviewing || HistoryPanel.Visibility != Visibility.Visible;
        reviewing = false;
        SetExpanded(expand);
    }

    internal void ShowHistory(bool review)
    {
        reviewing = review;
        SetExpanded(true);
    }

    private void ToggleReview(object sender, RoutedEventArgs e)
    {
        bool expand = !reviewing || HistoryPanel.Visibility != Visibility.Visible;
        reviewing = true;
        SetExpanded(expand);
    }

    private void RememberCurrent(object sender, MouseButtonEventArgs e) => ((Button)sender).Tag = displayed;

    private void StudyLatest(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var pressed = button.Tag as Caption;
        button.Tag = null;
        if (session.History.Current is { } caption && (pressed == null || pressed == caption)) study(caption);
    }

    // Keep the newest-first list stationary while the user is reading older rows.
    private void HistoryScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalOffset <= 0) ResumeHistory();
        else if (session.Live && HistoryPanel.IsVisible)
            readingHistory = true;
    }

    private void ResumeHistory()
    {
        if (!readingHistory) return;
        readingHistory = false;
        SyncHistory();
    }

    private void RememberRow(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is Button button) button.Tag = button.DataContext;
    }

    private void StudyPrevious(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Caption caption } button) return;
        var pressed = button.Tag as Caption;
        button.Tag = null;
        if (pressed == null || pressed == caption) study(caption);
    }
}
