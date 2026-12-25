using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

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
        FollowKey.Visibility = error == 0 ? Visibility.Visible : Visibility.Collapsed;
        FollowError.Visibility = error == 0 ? Visibility.Collapsed : Visibility.Visible;
        FollowHint.Text = "Ctrl+Alt+K";
        if (error != 0)
            FollowError.Text = error == 1409 ? "快捷键已占用，请用跟看按钮" : $"快捷键不可用（{error}）";
    }

    internal void OnFollowShortcut(VideoWindow? foregroundWindow)
    {
        if (Follow.Live) Follow.Stop();
        else if (!configuring && operation == null) StartFollow(foregroundWindow);
    }

    private void ToggleFollow(object sender, RoutedEventArgs e)
    {
        if (Follow.Live)
        {
            ShowPanel();
            WindowState = WindowState.Minimized;
        }
        else ShowFollowPicker();
    }

    private void ShowFollowPicker()
    {
        var menu = new ContextMenu { PlacementTarget = FollowToggle, Placement = PlacementMode.Bottom };
        PopulateWindows(menu.Items, StartFollow);
        FollowToggle.ContextMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (FollowToggle.ContextMenu == menu) FollowToggle.ContextMenu = null;
        };
        menu.IsOpen = true;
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
        CloseReading();
        if (historyContext != null) Result.Clear();
        ClearContext();
        ClearAnswer();
        SetSource(target);
        bool returnFocus = IsActive;
        Follow.Start(target);
        ShowPanel();
        Topmost = false;
        WindowState = WindowState.Minimized;
        if (returnFocus) target.Activate();
    }

    private void ShowHistory(object sender, RoutedEventArgs e) => ShowPanel(review: Follow.Learning.Used);

    private void ShowPanel(bool review = false)
    {
        if (FollowPanel == null)
        {
            FollowPanel = new FollowWindow(Follow, StudyCaption, () => settings, writeNotes);
            FollowPanel.Closed += (_, _) => FollowPanel = null;
        }
        FollowPanel.ShowHistory(review);
        FollowPanel.Show();
    }

    private void UpdateFollowControls()
    {
        FollowToggle.IsEnabled = operation == null;
        FollowToggle.Content = Follow.Live ? "● 跟看中" : "跟看视频";
        FollowToggle.Foreground = Follow.Live ? (Brush)FindResource("Accent") : Foreground;
        FollowToggle.ToolTip = Follow.Live ? "显示跟看浮窗，可在浮窗中停止跟看" : "选择窗口开始本地跟看。开始新一轮会清空上次历史和小结。";
        History.Visibility = !Follow.Live && Follow.History.Lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        History.Content = Follow.Learning.Used ? "学习小结" : "历史";
        GuideText.Text = Follow.Live ? "点「跟看中」返回浮窗，可点读字幕或停止跟看。"
            : History.Visibility == Visibility.Visible ? "点「跟看视频」选择窗口。选定后会开始新一轮，清空上次历史和小结。"
            : "点「跟看视频」选择窗口，点字幕即可精读。开启「AI 学习提取」后，停止跟看即可回顾本次重点。";
    }

    private void StudyCaption(Caption caption) => StudyCaption(caption, inEditor: false);

    private async void StudyCaption(Caption caption, bool inEditor)
    {
        if (configuring || Follow.Target == null) return;
        if (!Follow.History.Lines.Contains(caption)) return;
        if (selected == Follow.Target && historySelection == caption && Result.Text == caption.Text &&
            studySession != null && (operation != null || studySession.HasSentence))
        {
            if (!inEditor) PresentReading(Follow.Target);
            if (studySession.CanRestore) RestoreSentence();
            else DisplayCard();
            return;
        }
        CancelOperation();
        Select(Follow.Target);
        SelectCaption(caption);
        if (!inEditor) PresentReading(Follow.Target);
        await RunAsync(null, study: true);
    }

    private void SelectCaption(Caption caption)
    {
        SetLine(caption.Text);
        historySelection = caption;
        historyContext = Follow.History.Context(caption);
        UpdatePrivacy();
    }

    private void ClearContext()
    {
        if (historyContext == null) return;
        historySelection = null;
        historyContext = null;
        UpdatePrivacy();
    }

    private void UpdatePrivacy()
    {
        int count = string.IsNullOrEmpty(historyContext) ? 0 : historyContext.Count(c => c == '\n') + 1;
        ContextActions.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ContextCount.Text = $"已结合前 {count} 句";
        if (Follow.Learning.Enabled)
        {
            Privacy.Text = Follow.Live ? "AI 学习提取按句发送新句和修正。点读、切换重点或查词另附最多 8 句前文，可能收费。"
                : "正在整理学习小结，待处理的台词可能继续发送并计费。";
            return;
        }
        Privacy.Text = settings == null ? "未连接模型时仅在本机识别，不发送台词。"
            : studySession?.Card?.Topics.Count > 1
                ? (count > 0 ? "首次切换重点或查词会发送原句、所选内容和前文，可能收费。"
                    : "首次切换重点或查词会发送原句和所选内容，可能收费。截图不上传。")
            : count > 0 ? "精读和查词会发送原句、选词和前文，可能收费。编辑后不带前文。"
            : Follow.Live ? "在跟看窗口按精读快捷键会发送本句和最多 8 句前文，可能收费。截图不上传。"
            : "精读和查词会发送原句和选词，可能收费。截图不上传。";
    }
}
