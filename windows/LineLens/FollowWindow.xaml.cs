using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace LineLens;

public partial class FollowWindow : Window
{
    private readonly FollowSession session;
    private readonly Action<Caption> study;
    private readonly Func<ModelSettings?> settings;
    private readonly Action<string> writeNotes;
    private readonly ListCollectionView view;
    private DateTimeOffset? readingSince;
    private bool reviewing;
    private bool wasLive;

    internal FollowWindow(FollowSession session, Action<Caption> study, Func<ModelSettings?> settings, Action<string> writeNotes)
    {
        this.session = session;
        this.study = study;
        this.settings = settings;
        this.writeNotes = writeNotes;
        InitializeComponent();
        Left = Math.Max(SystemParameters.WorkArea.Left, SystemParameters.WorkArea.Right - Width - 16);
        Top = SystemParameters.WorkArea.Top + 16;
        view = new ListCollectionView(session.History.Lines);
        view.SortDescriptions.Add(new SortDescription(nameof(Caption.Time), ListSortDirection.Descending));
        view.Filter = item => readingSince == null || ((Caption)item).Time <= readingSince;
        HistoryList.ItemsSource = view;
        session.Changed += Refresh;
        session.Learning.Changed += RefreshLearning;
        Closed += (_, _) =>
        {
            session.Changed -= Refresh;
            session.Learning.Changed -= RefreshLearning;
            session.Learning.Disable();
            session.Stop();
            HistoryList.ItemsSource = null;
            view.DetachFromSourceCollection();
        };
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) Close();
        };
        Refresh();
    }

    private void Refresh()
    {
        Status.ToolTip = Status.Text = session.Status;
        SourceLabel.ToolTip = SourceLabel.Text = session.Target?.Title ?? "";
        Stop.Content = session.Live ? "停止跟看" : "收起";
        LiveCard.Visibility = StudyCurrent.Visibility = session.Live ? Visibility.Visible : Visibility.Collapsed;
        Actions.Visibility = session.Live || session.Learning.Used ? Visibility.Visible : Visibility.Collapsed;
        var current = session.History.Current;
        CurrentLine.ToolTip = current?.Text;
        CurrentLine.Text = current?.Text ?? "等待画面中的英文字幕";
        StudyCurrent.IsEnabled = current != null;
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

    private void UpdateLabels()
    {
        int count = session.History.Lines.Count;
        bool expanded = HistoryPanel.Visibility == Visibility.Visible;
        Expand.Content = session.Live && expanded && !reviewing ? $"收起 · {count}" : $"历史 · {count}";
        Hint.Text = session.Live ? "点精读或原句会发送本句及最多 8 句前文。"
            : "点原句精读会附带最多 8 句前文。新跟看将替换本次记录。";
        HistoryList.Visibility = reviewing ? Visibility.Collapsed : Visibility.Visible;
        ReviewPane.Visibility = reviewing ? Visibility.Visible : Visibility.Collapsed;
        var learning = session.Learning;
        ReviewButton.Content = session.Live ? $"重点 · {reviewCount}" : $"学习小结 · {reviewCount}";
        CopyReview.Visibility = !session.Live && reviewing && reviewCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        ReviewButton.Visibility = learning.Used ? Visibility.Visible : Visibility.Collapsed;
        ReviewButton.FontWeight = reviewing ? FontWeights.Bold : FontWeights.Normal;
        Expand.FontWeight = expanded && !reviewing ? FontWeights.Bold : FontWeights.Normal;
        Empty.Visibility = (reviewing ? ReviewList.Items.Count == 0 : count == 0) ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = !reviewing ? "还没有识别到英文字幕。" : learning.Error != null ? "提取未完成，可重试。"
            : learning.Enabled ? "提取到的重点会显示在这里。"
            : learning.Incomplete ? "提取已取消，未生成学习重点。" : "本次暂无可复习的重点。";
    }

    internal void SetExpanded(bool expanded)
    {
        DismissConsent();
        if (!expanded)
        {
            ResumeHistory();
            reviewing = false;
        }
        LiveArea.Height = expanded ? new GridLength(session.Live ? 86 : 0) : new GridLength(1, GridUnitType.Star);
        HistoryArea.Height = expanded ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        HistoryPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        MinHeight = expanded ? (session.Live ? 410 : 360) : 266;
        var area = SystemParameters.WorkArea;
        Height = expanded ? Math.Min(520, area.Height - 32) : 278;
        Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
        UpdateLabels();
    }

    private void StopOrClose(object sender, RoutedEventArgs e)
    {
        if (session.Live) session.Stop();
        else if (!session.Learning.Enabled) Close();
    }

    private void ToggleHistory(object sender, RoutedEventArgs e)
    {
        bool expand = !session.Live || reviewing || HistoryPanel.Visibility != Visibility.Visible;
        reviewing = false;
        SetExpanded(expand);
    }

    internal void ShowHistory()
    {
        reviewing = false;
        SetExpanded(true);
    }

    private void ToggleReview(object sender, RoutedEventArgs e)
    {
        bool expand = !session.Live || !reviewing || HistoryPanel.Visibility != Visibility.Visible;
        reviewing = expand;
        SetExpanded(expand);
    }

    private void StudyLatest(object sender, RoutedEventArgs e)
    {
        if (session.History.Current is { } caption) study(caption);
    }

    // Keep the newest-first list stationary while the user is reading older rows.
    private void HistoryScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalOffset <= 0) ResumeHistory();
        else if (session.Live && HistoryPanel.IsVisible)
            readingSince ??= session.History.Lines.LastOrDefault()?.Time;
    }

    private void ResumeHistory()
    {
        if (readingSince == null) return;
        readingSince = null;
        view.Refresh();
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
