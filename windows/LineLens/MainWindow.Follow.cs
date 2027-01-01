using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LineLens;

public partial class MainWindow
{
    private string? historyContext;
    internal FollowSession Follow { get; }
    internal FollowWindow? FollowPanel { get; private set; }

    internal void ShowFollowShortcut(VideoChord chord, int error = 0)
    {
        FollowKey.Visibility = error == 0 ? Visibility.Visible : Visibility.Collapsed;
        FollowError.Visibility = error == 0 ? Visibility.Collapsed : Visibility.Visible;
        FollowHint.Text = error == 0 ? chord.ToString() : "";
    }

    internal void OnFollowShortcut(VideoWindow? foregroundWindow)
    {
        if (Follow.Live) Follow.Stop();
        else if (!Configuring && operation == null) StartFollow(foregroundWindow, settings);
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
        var model = settings;
        var extraction = new MenuItem
        {
            Header = model == null ? "AI 提取（未连接模型，只识别字幕）"
                : !model.AllowText ? "AI 提取（未授权发送，只识别字幕）" : "AI 提取",
            IsCheckable = true, IsEnabled = model?.AllowText == true,
            IsChecked = model?.AllowText == true && Follow.Extraction.Enabled, StaysOpenOnClick = true
        };
        extraction.Click += (_, _) =>
        {
            Follow.Extraction.Choose(extraction.IsChecked);
            if (Follow.Extraction.Error is { } error) ShowError(error);
        };
        PopulateWindows(menu.Items, target => StartFollow(target, model == settings ? model : null));
        menu.Items.Insert(0, new Separator());
        menu.Items.Insert(0, extraction);
        FollowToggle.ContextMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (FollowToggle.ContextMenu == menu) FollowToggle.ContextMenu = null;
        };
        menu.IsOpen = true;
    }

    private void StartFollow(VideoWindow? target, ModelSettings? model)
    {
        try
        {
            if (target == null) throw new InvalidOperationException("请先选择或切换到视频窗口。");
            target.Validate();
        }
        catch (InvalidOperationException ex)
        {
            ShowTargetError(ex.Message);
            return;
        }
        CloseReading();
        if (historyContext != null) Result.Clear();
        ClearContext();
        ClearAnswer();
        SetSource(target);
        bool returnFocus = IsActive;
        Follow.Start(target, model);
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
            FollowPanel = new FollowWindow(Follow, StudyCaption, PermissionCandidate, writeNotes, Book);
            FollowPanel.GrantText += service => GrantPermission(service, discoveredSelection || settings == null);
            FollowPanel.Closed += (_, _) => { FollowPanel = null; UpdateStandby(); };
        }
        Standby?.Hide();
        FollowPanel.ShowHistory(review);
        FollowPanel.Show();
    }

    private void UpdateFollowControls()
    {
        FollowToggle.IsEnabled = operation == null;
        FollowToggle.Content = Follow.Live ? "● 跟看中" : "跟看视频";
        FollowToggle.SetResourceReference(ForegroundProperty, Follow.Live ? "Accent" : "Ink");
        FollowToggle.ToolTip = Follow.Live ? "显示跟看浮窗，可在浮窗中停止跟看" : "选择视频窗口和 AI 提取偏好。开始新一轮会清空上次历史和小结。";
        History.Visibility = !Follow.Live && Follow.History.Lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        History.Content = Follow.Learning.Used ? "学习小结" : "历史";
        GuideText.Text = Follow.Live ? "点「跟看中」返回浮窗，可点读字幕或停止跟看。"
            : History.Visibility == Visibility.Visible ? "点「跟看视频」选择窗口。选定后会开始新一轮，清空上次历史和小结。"
            : LocalMode ? (StudyKey.Visibility == Visibility.Visible ? $"暂停视频后按 {ShortcutLabel.Text}，" : "") +
                "点击英文单词听发音、查释义。点 ☆ 保存单词和原句，在单词本里连接墨墨。"
            : "点「跟看视频」选择窗口和 AI 提取偏好，点字幕即可精读。";
    }

    private void StudyCaption(Caption caption) => StudyCaption(caption, inEditor: false);

    private async void StudyCaption(Caption caption, bool inEditor)
    {
        if (Configuring || Follow.Target == null) return;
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
        readingStill = caption.Still;
        historySelection = caption;
        historyContext = Follow.History.Context(caption);
        UpdateContext();
    }

    private void ClearContext()
    {
        if (historyContext == null) return;
        historySelection = null;
        historyContext = null;
        UpdateContext();
    }

    private void UpdateContext()
    {
        int count = string.IsNullOrEmpty(historyContext) ? 0 : historyContext.Count(c => c == '\n') + 1;
        ContextActions.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ContextCount.Text = LocalMode ? "" : $"已结合前 {count} 句";
    }
}
