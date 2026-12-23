using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace LineLens;

public partial class FollowWindow : Window
{
    private readonly FollowSession session;
    private readonly Action<Caption> study;
    private readonly ListCollectionView view;
    private DateTimeOffset? readingSince;

    internal FollowWindow(FollowSession session, Action<Caption> study)
    {
        this.session = session;
        this.study = study;
        InitializeComponent();
        Left = Math.Max(SystemParameters.WorkArea.Left, SystemParameters.WorkArea.Right - Width - 16);
        Top = SystemParameters.WorkArea.Top + 16;
        view = new ListCollectionView(session.History.Lines);
        view.SortDescriptions.Add(new SortDescription(nameof(Caption.Time), ListSortDirection.Descending));
        view.Filter = item => readingSince == null || ((Caption)item).Time <= readingSince;
        HistoryList.ItemsSource = view;
        session.Changed += Refresh;
        Closed += (_, _) =>
        {
            session.Changed -= Refresh;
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
        LiveCard.Visibility = Actions.Visibility = session.Live ? Visibility.Visible : Visibility.Collapsed;
        var current = session.History.Current;
        CurrentLine.ToolTip = current?.Text;
        CurrentLine.Text = current?.Text ?? "等待画面中的英文字幕";
        StudyCurrent.IsEnabled = current != null;
        Empty.Visibility = session.History.Lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!session.Live) SetExpanded(true);
        else UpdateLabels();
    }

    private void UpdateLabels()
    {
        int count = session.History.Lines.Count;
        Expand.Content = HistoryPanel.Visibility == Visibility.Visible ? $"收起历史 · {count}" : $"历史 · {count}";
        Hint.Text = session.Live
            ? "本地跟看 · 点精读或历史行才发送本句及最多 8 句前文"
            : $"共 {count} 句 · 点历史行发送本句及最多 8 句前文精读。新跟看会替换历史。";
    }

    internal void SetExpanded(bool expanded)
    {
        if (!expanded) ResumeHistory();
        LiveArea.Height = expanded ? new GridLength(session.Live ? 80 : 0) : new GridLength(1, GridUnitType.Star);
        HistoryArea.Height = expanded ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        HistoryPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        MinHeight = expanded ? 360 : 228;
        var area = SystemParameters.WorkArea;
        Height = expanded ? Math.Min(520, area.Height - 32) : 240;
        Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
        UpdateLabels();
    }

    private void StopOrClose(object sender, RoutedEventArgs e)
    {
        if (session.Live) session.Stop();
        else Close();
    }

    private void ToggleHistory(object sender, RoutedEventArgs e) =>
        SetExpanded(HistoryPanel.Visibility != Visibility.Visible);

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
