using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LineLens;

public partial class FollowWindow
{
    private ModelSettings? proposed;
    private int reviewCount;
    private double previousHeight;
    private double previousMinimum;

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
            LearningStatus.Text = "请先在主窗口设置模型。";
            return;
        }
        proposed = model;
        string provider = model.Provider == Provider.Custom ? "兼容服务" : model.Provider.ToString();
        Destination.Text = $"{provider} · {model.Model}\n{model.Endpoint().Authority}";
        previousHeight = Height;
        previousMinimum = MinHeight;
        Consent.Visibility = Visibility.Visible;
        Consent.Measure(new Size(MinWidth - 56, double.PositiveInfinity));
        var area = SystemParameters.WorkArea;
        MinHeight = Math.Min(area.Height, previousMinimum + Consent.DesiredSize.Height);
        Height = Math.Min(area.Height, previousHeight + Consent.DesiredSize.Height);
        Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
    }

    internal void DismissConsent()
    {
        if (proposed == null) return;
        proposed = null;
        Consent.Visibility = Visibility.Collapsed;
        MinHeight = previousMinimum;
        Height = previousHeight;
    }

    private void DeclineExtraction(object sender, RoutedEventArgs e) => DismissConsent();

    private void ConfirmExtraction(object sender, RoutedEventArgs e)
    {
        var model = proposed;
        DismissConsent();
        if (model == null || settings() != model || !session.Live || session.Learning.Paused) return;
        session.Learning.Enable(model, session.History.Current, DateTimeOffset.Now);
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
        bool partial = !session.Live && !learning.Enabled && learning.Incomplete && reviewCount > 0;
        OptIn.IsChecked = learning.Enabled;
        OptIn.IsEnabled = !learning.Paused || learning.Enabled;
        OptIn.Visibility = session.Live ? Visibility.Visible : Visibility.Collapsed;
        Retry.Visibility = learning.Error != null && !learning.Paused ? Visibility.Visible : Visibility.Collapsed;
        Stop.Visibility = finalBatch ? Visibility.Collapsed : Visibility.Visible;
        CancelBatch.Visibility = finalBatch ? Visibility.Visible : Visibility.Collapsed;
        LearningBar.Visibility = session.Live || learning.Enabled || partial ? Visibility.Visible : Visibility.Collapsed;
        LearningStatus.Foreground = learning.Error != null ? Brushes.Firebrick : Brushes.DarkSlateGray;
        LearningStatus.Text = learning.Error ?? (partial ? "部分提取已取消，仅显示已完成的重点。"
            : learning.Paused ? "等待视频恢复" : !learning.Enabled ? "未开启 · 仅本地跟看"
            : !session.Live ? "正在整理剩余字幕…" : learning.Busy ? "正在分批提取…" : "已开启 · 收集后续台词");
        ReviewList.ItemsSource = review.GroupBy(item => item.Point.Kind)
            .Select(group => new { group.Key, Count = group.Count(), Items = group.ToList() }).ToList();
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
        try
        {
            writeNotes(string.Join("\n\n", review.GroupBy(item => item.Point.Kind)
                .SelectMany(group => group.Select(item => item.Note))));
            Hint.Text = "已复制小结和原句。";
        }
        catch (ExternalException) { Hint.Text = "剪贴板正忙，请重试。"; }
    }
}
