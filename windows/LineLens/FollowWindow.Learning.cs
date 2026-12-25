using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace LineLens;

public partial class FollowWindow
{
    private ModelSettings? proposed;
    private int reviewCount;
    private IReadOnlyList<ReviewItem> shownReview = [];

    private void ToggleExtraction(object sender, RoutedEventArgs e)
    {
        if (session.Learning.Enabled)
        {
            session.Learning.Disable();
            return;
        }
        OptIn.IsChecked = false;
        if (proposed != null) { DismissConsent(); return; }
        if (settings() is not { } model)
        {
            LearningHint.Text = "请先在主窗口设置模型。";
            return;
        }
        proposed = model;
        string provider = model.Provider == Provider.Custom ? "兼容服务" : model.Provider.ToString();
        Destination.Text = $"{provider} · {model.Model}\n{model.Endpoint().Authority}";
        Consent.Visibility = Visibility.Visible;
        ResizePanel();
    }

    internal void DismissConsent()
    {
        if (proposed == null) return;
        proposed = null;
        Consent.Visibility = Visibility.Collapsed;
        ResizePanel();
    }

    private void DeclineExtraction(object sender, RoutedEventArgs e) => DismissConsent();

    private void ConfirmExtraction(object sender, RoutedEventArgs e)
    {
        var model = proposed;
        DismissConsent();
        if (model == null || settings() != model || !session.Live || session.Learning.Paused) return;
        session.Learning.Enable(model, session.History.Current);
    }

    private void RetryExtraction(object sender, RoutedEventArgs e) => session.Learning.Retry();
    private void DisableExtraction(object sender, RoutedEventArgs e) => session.Learning.Disable();

    private void RefreshLearning()
    {
        var learning = session.Learning;
        if (learning.Paused || !session.Live) DismissConsent();
        if (!learning.Used) reviewing = false;
        var review = learning.Review;
        reviewCount = review.Count;
        bool finalBatch = !session.Live && learning.Enabled;
        bool partial = !session.Live && learning.DiscardedCount > 0 && reviewCount > 0;
        OptIn.IsChecked = learning.Enabled;
        OptIn.IsEnabled = !learning.Paused || learning.Enabled;
        LearningSwitch.Visibility = session.Live ? Visibility.Visible : Visibility.Collapsed;
        Retry.Visibility = learning.Error != null && !learning.Paused ? Visibility.Visible : Visibility.Collapsed;
        Stop.Visibility = finalBatch ? Visibility.Collapsed : Visibility.Visible;
        CancelBatch.Visibility = finalBatch ? Visibility.Visible : Visibility.Collapsed;
        LearningBar.Visibility = session.Live || learning.Enabled || partial ? Visibility.Visible : Visibility.Collapsed;
        Actions.Margin = new Thickness(0, LearningBar.Visibility == Visibility.Visible ? 3 : 11, 0, 0);
        LearningHint.Text = learning.Paused ? "等待视频恢复" : !learning.Enabled ? "仅本地 · 开启后可能收费"
            : learning.Error != null ? "提取已暂停" : "下划线预标 · 彩色粗体已确认";
        LearningHint.ToolTip = learning.Enabled ? "词汇为绿色，短语为蓝色，句式为橙色。关闭开关可取消剩余提取。"
            : "每次跟看需单独确认。确认后立即提交当前句，后续可能逐句计费。";
        ExtractionNotice.Visibility = finalBatch || partial || learning.Error != null ? Visibility.Visible : Visibility.Collapsed;
        LearningStatus.Foreground = ColorOf(learning.Error != null ? "Amber" : "Secondary");
        LearningStatus.ToolTip = learning.Error;
        LearningStatus.Text = learning.Paused && session.Live ? "提取中断，视频恢复后可重试"
            : learning.Error != null ? $"{(learning.Unmatched ? "未匹配到原句" : "提取失败")} · {learning.PendingCount} 句待处理"
            : partial ? $"已保留 {reviewCount} 项重点 · {(learning.End == ExtractionEnd.Cancelled ? "已取消" : "已中断")} {learning.DiscardedCount} 句提取"
            : $"正在整理 {learning.PendingCount} 句…";
        Retry.ToolTip = $"{learning.Error} 手动重试后继续处理队列，可能收费。";
        CancelBatch.ToolTip = $"取消剩余 {learning.PendingCount} 句，保留已完成的重点。已发送的请求无法撤回。";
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

    private void CopySummary(object sender, RoutedEventArgs e)
    {
        var review = session.Learning.Review;
        if (review.Count == 0) return;
        Hint.Visibility = Visibility.Visible;
        try
        {
            writeNotes(string.Join("\n\n", review.GroupBy(item => item.Point.Kind)
                .SelectMany(group => group.Select(item => item.Note))));
            Hint.Text = "已复制小结和原句。";
        }
        catch (ExternalException) { Hint.Text = "剪贴板正忙，请重试。"; }
    }
}
