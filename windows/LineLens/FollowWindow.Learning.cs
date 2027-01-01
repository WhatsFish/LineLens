using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace LineLens;

public partial class FollowWindow
{
    private int reviewCount;
    private IReadOnlyList<ReviewItem> shownReview = [];
    internal event Action<ModelSettings>? GrantText;
    private ModelSettings? requestedService;

    private void ClearExtractionPermission()
    {
        requestedService = null;
        ExtractionPermission.Visibility = Visibility.Collapsed;
    }

    private void AllowExtraction(object sender, RoutedEventArgs e)
    {
        if (!ExtractionPermission.IsVisible || requestedService is not { } service || settings() != service ||
            !session.Live || session.Learning.Paused) return;
        try
        {
            GrantText?.Invoke(service);
            if (settings() is not { AllowText: true } granted || !service.SameRecipient(granted)) return;
            ClearExtractionPermission();
            session.Extraction.Choose(true);
            session.Learning.Enable(granted, session.History.Current);
        }
        catch (StudyException ex) { LearningHint.Text = ex.Message; }
    }

    private void ToggleExtraction(object sender, RoutedEventArgs e)
    {
        var learning = session.Learning;
        if (learning.Enabled)
        {
            session.Extraction.Choose(false);
            learning.Disable();
            return;
        }
        if (!session.Live || learning.Paused)
        {
            OptIn.IsChecked = false;
            return;
        }
        if (settings() is not { } model)
        {
            OptIn.IsChecked = false;
            LearningHint.Text = "请先在主窗口设置模型。";
            return;
        }
        if (!model.AllowText)
        {
            OptIn.IsChecked = false;
            requestedService = model;
            ExtractionPermission.Present(model, "");
            LearningHint.Text = "尚未开启提取";
            return;
        }
        session.Extraction.Choose(true);
        learning.Enable(model, session.History.Current);
    }

    private void RetryExtraction(object sender, RoutedEventArgs e) => session.Learning.Retry();
    private void DisableExtraction(object sender, RoutedEventArgs e) => session.Learning.Disable();

    internal void RefreshLearning()
    {
        var learning = session.Learning;
        if (!session.Live || learning.Paused || settings() != requestedService) ClearExtractionPermission();
        if (!learning.Used) reviewing = false;
        var review = learning.Review;
        reviewCount = review.Count;
        bool finalBatch = !session.Live && learning.Enabled;
        bool partial = !session.Live && learning.DiscardedCount > 0 && reviewCount > 0;
        OptIn.IsChecked = learning.Enabled;
        OptIn.IsEnabled = learning.Enabled || (!learning.Paused && settings() != null);
        Retry.Visibility = learning.Error != null && !learning.Paused ? Visibility.Visible : Visibility.Collapsed;
        Stop.Visibility = finalBatch ? Visibility.Collapsed : Visibility.Visible;
        CancelBatch.Visibility = finalBatch ? Visibility.Visible : Visibility.Collapsed;
        LearningBar.Visibility = finalBatch || partial || learning.Error != null ? Visibility.Visible : Visibility.Collapsed;
        Actions.Margin = new Thickness(0, session.Live || LearningBar.Visibility == Visibility.Visible ? 3 : 11, 0, 0);
        LearningHint.Text = session.Extraction.Error ?? (learning.Paused ? "等待视频恢复" : learning.Error != null ? "提取已暂停"
            : learning.Busy ? learning.WaitStatus ?? "正在提取…" : learning.Enabled && learning.LastBatchSkipped ? "未匹配的重点已跳过"
            : learning.Enabled ? "" : settings() is not { } model ? "未连接模型，仅本地识别"
            : !model.AllowText ? "仅本地识别 · 点击 AI 提取可授权"
            : session.Extraction.Enabled ? "本轮仅本地识别" : "");
        OptIn.ToolTip = learning.Enabled ? "下划线为预标，彩色粗体为已确认的重点。" : null;
        ExtractionNotice.Visibility = finalBatch || partial || learning.Error != null ? Visibility.Visible : Visibility.Collapsed;
        LearningStatus.Foreground = ColorOf(learning.Error != null ? "Amber" : "Secondary");
        LearningStatus.ToolTip = learning.Error;
        LearningStatus.Text = learning.Paused && session.Live ? "提取中断，视频恢复后可重试"
            : learning.Error != null ? $"提取失败 · {learning.PendingCount} 句待处理"
            : partial ? $"已保留 {reviewCount} 项重点 · {(learning.End == ExtractionEnd.Cancelled ? "已取消" : "已中断")} {learning.DiscardedCount} 句提取"
            : learning.WaitStatus ?? $"正在整理 {learning.PendingCount} 句…";
        Retry.ToolTip = learning.Error;
        CancelBatch.ToolTip = $"取消剩余 {learning.PendingCount} 句，保留已完成的重点。";
        if (!shownReview.SequenceEqual(review))
        {
            shownReview = review;
            ReviewList.ItemsSource = review.GroupBy(item => item.Point.Kind)
                .Select(group => new { group.Key, Count = group.Count(), Items = group.ToList() }).ToList();
        }
        UpdateLabels();
    }

    private void StudyPointSource(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ReviewItem item } && item.Source == item.Caption.Text)
            study(item.Caption);
    }

    private void LoadReviewStar(object sender, RoutedEventArgs e) => UpdateReviewStar((BookmarkButton)sender);
    private void BindReviewStar(object sender, DependencyPropertyChangedEventArgs e) => UpdateReviewStar((BookmarkButton)sender);
    private void UpdateReviewStar(BookmarkButton star)
    {
        if (star.DataContext is ReviewItem item)
            star.Bind(book, NotebookEntry.Create(new(item.Point.Kind, item.Point.Quote, item.Point.Meaning), item.Source),
                () => item.Caption.Text == item.Source ? item.Caption.Still : null);
        else star.Bind(book, null);
    }

    private void CopySummary(object sender, RoutedEventArgs e)
    {
        var review = session.Learning.Review;
        if (review.Count == 0) return;
        CopyFeedback.Visibility = Visibility.Visible;
        try
        {
            writeNotes(string.Join("\n\n", review.GroupBy(item => item.Point.Kind)
                .SelectMany(group => group.Select(item => item.Note))));
            CopyFeedback.Text = "已复制小结和原句。";
        }
        catch (ExternalException) { CopyFeedback.Text = "剪贴板正忙，请重试。"; }
    }
}
