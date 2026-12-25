using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;

namespace LineLens;

public partial class MainWindow
{
    private StudyShortcut? followShortcut;
    private string? historyContext;
    internal FollowSession Follow { get; } = new();
    internal FollowWindow? FollowPanel { get; private set; }

    private void RegisterFollowShortcut()
    {
        try
        {
            followShortcut = new StudyShortcut((HwndSource)PresentationSource.FromVisual(this), 'K',
                () => OnFollowShortcut(Follow.Live ? null : foreground?.Invoke()));
            ShowFollowShortcut();
        }
        catch (Win32Exception ex) { ShowFollowShortcut(ex.NativeErrorCode); }
    }

    internal void ShowFollowShortcut(int error = 0)
    {
        FollowHint.Text = error switch
        {
            0 => "Ctrl+Alt+K 跟看",
            1409 => "Ctrl+Alt+K 占用，请用跟看按钮",
            _ => $"跟看热键不可用（{error}），请用按钮"
        };
        FollowHint.Foreground = error == 0 ? ShortcutLabel.Foreground : ShortcutError.Foreground;
    }

    internal void OnFollowShortcut(VideoWindow? foregroundWindow)
    {
        if (Follow.Live) Follow.Stop();
        else if (!configuring && operation == null) StartFollow(foregroundWindow);
    }

    private void ToggleFollow(object sender, RoutedEventArgs e)
    {
        if (Follow.Live) Follow.Stop();
        else StartFollow(selected);
    }

    private void StartFollow(VideoWindow? target)
    {
        try
        {
            if (target == null) throw new InvalidOperationException("请先选择或切换到视频窗口。");
            target.Validate();
        }
        catch (InvalidOperationException ex)
        {
            RestoreWindow();
            ShowError(ex.Message);
            return;
        }
        if (historyContext != null) Result.Clear();
        SetSource(target);
        bool returnFocus = IsActive;
        Follow.Start(target);
        ShowPanel(expanded: false);
        Topmost = false;
        WindowState = WindowState.Minimized;
        if (returnFocus) target.Activate();
    }

    private void ShowHistory(object sender, RoutedEventArgs e) => ShowPanel(expanded: true);

    private void ShowPanel(bool expanded)
    {
        if (FollowPanel == null)
        {
            FollowPanel = new FollowWindow(Follow, StudyCaption, () => settings, writeNotes);
            FollowPanel.Resources.MergedDictionaries.Add(Resources);
            FollowPanel.Closed += (_, _) => FollowPanel = null;
        }
        if (expanded) FollowPanel.ShowHistory();
        else FollowPanel.SetExpanded(false);
        FollowPanel.Show();
    }

    private void UpdateFollowControls()
    {
        FollowToggle.IsEnabled = Follow.Live || (selected != null && operation == null);
        FollowToggle.Content = Follow.Live ? "停止跟看" : "跟看视频";
        FollowToggle.ToolTip = Follow.Live ? "停止本地识别，保留本次历史" : "选择窗口开始本地跟看，开始新一轮会清空上次历史。";
        History.ToolTip = Follow.Live ? "展开跟看历史" : "查看上次跟看的字幕";
        History.Visibility = Follow.History.Lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        History.Content = $"历史 {Follow.History.Lines.Count}";
    }

    private async void StudyCaption(Caption caption)
    {
        if (configuring || Follow.Target == null) return;
        if (!Follow.History.Lines.Contains(caption)) return;
        CancelOperation();
        Select(Follow.Target);
        Result.Text = caption.Text;
        historyContext = Follow.History.Context(caption);
        UpdatePrivacy();
        RestoreWindow();
        await RunAsync(null, study: true);
    }

    private void ClearContext()
    {
        if (historyContext == null) return;
        historyContext = null;
        UpdatePrivacy();
    }

    private void UpdatePrivacy()
    {
        if (Follow.Learning.Enabled)
        {
            Privacy.Text = "AI 学习提取已开启 · 跟看字幕将分批发送。点读还会附带最多 8 句前文。";
            return;
        }
        Privacy.Text = settings == null ? "未配置模型时只在本机识别，不会发送台词。"
            : !string.IsNullOrEmpty(historyContext)
                ? $"精读和查词会发送本句、选词及前 {historyContext.Count(c => c == '\n') + 1} 句。编辑后不带前文。"
                : "仅发送原句和选词，截图不上传。模型可能收费。";
    }
}
