using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LineLens;

public partial class MainWindow : Window
{
    private VideoWindow? selected;
    private SampleWindow? sample;
    private readonly SettingsStore store;
    private readonly Func<VideoWindow?>? foreground;
    private readonly Action<string> writeNotes;
    private string notes = "";
    private ModelSettings? settings;
    private StudyShortcut? shortcut;
    private CancellationTokenSource? operation;
    private CancellationTokenSource? discovery;
    private string[] models = [];
    private bool configuring;
    private bool quitting;
    internal TrayIcon? Tray { get; private set; }

    [STAThread]
    public static void Main() => new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }.Run(new MainWindow());

    public MainWindow() : this(SettingsStore.ForUser(), VideoWindow.Foreground, ModelSettings.MagpieAddress)
    {
        EnableTray();
    }

    internal void EnableTray()
    {
        Application.Current.SessionEnding += SessionEnding;
        Loaded += (_, _) => Tray ??= new TrayIcon((HwndSource)PresentationSource.FromVisual(this),
            RestoreWindow, Quit, () =>
            {
                if (!IsVisible) RestoreWindow();
                ShowError("无法显示托盘图标，关闭主窗口将退出 LineLens。");
            });
    }

    private void SessionEnding(object sender, SessionEndingCancelEventArgs e) => quitting = true;

    private void Quit()
    {
        quitting = true;
        Close();
    }

    private void RestoreWindow()
    {
        if (quitting) return;
        if (configuring)
        {
            OwnedWindows.OfType<SettingsWindow>().FirstOrDefault()?.Activate();
            return;
        }
        CloseReading();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        Activate();
    }

    internal MainWindow(SettingsStore store, Func<VideoWindow?>? foreground, string? magpieAddress = null,
        Action<string>? writeNotes = null)
    {
        this.store = store;
        this.foreground = foreground;
        this.writeNotes = writeNotes ?? Clipboard.SetText;
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Height < 680;
            Result.MaxLines = compact ? 2 : 3;
            Result.FontSize = compact ? 18 : 21;
        };
        try
        {
            settings = store.Load();
            if (settings == null && magpieAddress != null)
            {
                async void DiscoverOnce(object sender, RoutedEventArgs e)
                {
                    Loaded -= DiscoverOnce;
                    await DiscoverAsync(magpieAddress);
                }
                Loaded += DiscoverOnce;
            }
        }
        catch (StudyException ex) { ShowError(ex.Message); }
        UpdateModel();
        Follow.Learning.Changed += UpdatePrivacy;
        Follow.Changed += () =>
        {
            if (!Follow.Live && historyContext != null) CancelOperation();
            UpdateFollowControls();
            UpdatePrivacy();
        };
        Activated += (_, _) => { if (FollowPanel != null) FollowPanel.Topmost = false; };
        Deactivated += (_, _) => { if (!configuring && FollowPanel != null) FollowPanel.Topmost = true; };
        if (foreground != null) SourceInitialized += (_, _) =>
        {
            RegisterShortcut(foreground, alternate: false);
            RegisterFollowShortcut();
        };
        Closed += (_, _) => sample?.Close();
    }

    private async Task DiscoverAsync(string address)
    {
        using var current = new CancellationTokenSource();
        discovery = current;
        ModelName.Text = "正在连接本机 Magpie…";
        try
        {
            var ids = await Tutor.ModelsAsync(ModelSettings.Magpie(address: address), current.Token);
            if (current.IsCancellationRequested) return;
            models = ids;
            settings = ModelSettings.Magpie(Tutor.PreferredModel(ids), address);
            UpdateModel();
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (StudyException ex)
        {
            if (current.IsCancellationRequested) return;
            ModelName.Text = "Magpie 未连接 · 仍可本地识别";
            ConnectionError.Text = $"{ex.Message} 确认本机 Magpie 已启动，在「模型设置」中刷新或手填。";
            ConnectionError.Visibility = Visibility.Visible;
        }
        finally { discovery = null; }
    }

    internal bool UsesAlternate { get; private set; }

    private void RegisterShortcut(Func<VideoWindow?> resolve, bool alternate)
    {
        try
        {
            BindStudyShortcut('L', alternate, resolve);
            ShowStudyShortcut(alternate);
        }
        catch (Win32Exception ex) when (!alternate && ex.NativeErrorCode == 1409)
        {
            RegisterShortcut(resolve, alternate: true);
        }
        catch (Win32Exception ex) { ShowStudyShortcut(alternate, ex.NativeErrorCode); }
    }

    internal void ShowStudyShortcut(bool alternate, int error = 0)
    {
        UsesAlternate = alternate && error == 0;
        ShortcutLabel.Text = alternate ? "Shift+Ctrl+Alt+L 精读" : "Ctrl+Alt+L 精读";
        ShortcutLabel.Visibility = error == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShortcutError.Visibility = error == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (error != 0)
            ShortcutError.Text = error == 1409 ? "精读热键占用，请手动取句" : $"精读热键不可用（{error}）";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        CloseReading();
        Follow.Learning.Disable();
        FollowPanel?.Close();
        Follow.Stop();
        CancelOperation();
        if (!quitting && Tray?.EnsureRegistered() == true)
        {
            e.Cancel = true;
            Topmost = false;
            sample?.Close();
            Hide();
            return;
        }
        quitting = true;
        Application.Current.SessionEnding -= SessionEnding;
        Tray?.Dispose();
        shortcut?.Dispose();
        followShortcut?.Dispose();
        discovery?.Cancel();
    }

    internal void BindStudyShortcut(char key, bool alternate, Func<VideoWindow?> resolve)
    {
        shortcut = new StudyShortcut((HwndSource)PresentationSource.FromVisual(this), key,
            () => OnShortcut(resolve), alternate);
    }

    internal async void OnShortcut(Func<VideoWindow?> resolve)
    {
        if (configuring) return;
        var target = resolve();
        if (target == null)
        {
            if (operation == null)
            {
                RestoreWindow();
                ShowError("请先切换到视频窗口再按快捷键，不能捕获桌面或本应用。");
            }
            return;
        }

        CancelOperation();
        Select(target);
        PresentReading(target);
        await RunAsync(target, study: true);
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (!e.IsRepeat) e.Handled = HandleShortcut(e.Key, Keyboard.Modifiers);
    }

    internal bool HandleShortcut(Key key, ModifierKeys modifiers)
    {
        if (configuring) return false;
        if (key == Key.Escape)
        {
            if ((Reading?.Lookup ?? Lookup).ContextMenu is { IsOpen: true } menu) menu.IsOpen = false;
            else if (Reading?.Previous.ContextMenu is { IsOpen: true } previous) previous.IsOpen = false;
            else ReturnToVideo();
            return true;
        }
        if (operation != null) return false;
        if (key == Key.D && modifiers == ModifierKeys.Control)
        {
            if (Lookup.IsEnabled) OpenWords();
            else Notice("请输入包含实义词的英文台词。");
            return true;
        }
        if (key == Key.Enter && modifiers == ModifierKeys.Control && Study.IsEnabled)
        {
            SubmitSentence();
            return true;
        }
        if (key == Key.C && modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && CopyNotes.IsEnabled)
        {
            CopyNote();
            return true;
        }
        return false;
    }

    private void Dismiss(object sender, RoutedEventArgs e) => ReturnToVideo();

    private void ReturnToVideo()
    {
        CloseReading();
        CancelOperation();
        Topmost = false;
        WindowState = WindowState.Minimized;
        selected?.Activate();
    }

    private void Configure(object sender, RoutedEventArgs e)
    {
        configuring = true;
        try
        {
            var dialog = new SettingsWindow(store, settings, models) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            Follow.Learning.Disable();
            FollowPanel?.DismissConsent();
            discovery?.Cancel();
            models = dialog.Models;
            settings = dialog.Value;
            ClearContext();
            UpdateModel();
            Notice(settings == null ? "已清除设置，仅本地识别。" : "已启用模型。保存设置不会发送台词。");
        }
        finally { configuring = false; }
    }

    private void UpdateModel()
    {
        ConnectionError.Visibility = Visibility.Collapsed;
        string provider = settings?.Provider == Provider.Custom ? "兼容服务" : settings?.Provider.ToString() ?? "";
        ModelName.Text = settings == null ? "尚未配置模型" : $"{provider}  ·  {settings.Model}";
        UpdatePrivacy();
        if (operation != null) return;
        ClearAnswer();
        Answer.Document.Blocks.Add(new Paragraph(new Run(settings == null
            ? "打开「模型设置」连接服务。也可以先试用本地字幕识别。"
            : "输入或识别台词后，按 Ctrl+Enter 精读整句，或按 Ctrl+D 选择单词。")) { Foreground = Brushes.SlateGray });
    }

    private void ChooseSource(object sender, RoutedEventArgs e)
    {
        try
        {
            var menu = new ContextMenu { PlacementTarget = SourceButton, Placement = PlacementMode.Bottom };
            foreach (var window in VideoWindow.Available())
            {
                var label = new TextBlock { Text = window.ToString(), MaxWidth = 520, TextTrimming = TextTrimming.CharacterEllipsis };
                var item = new MenuItem { Header = label, ToolTip = window.ToString() };
                item.Click += (_, _) => Select(window);
                menu.Items.Add(item);
            }
            if (menu.Items.Count == 0)
                menu.Items.Add(new MenuItem { Header = "请先打开或还原视频窗口。", IsEnabled = false });
            menu.IsOpen = true;
        }
        catch (Win32Exception ex)
        {
            ShowError($"无法列出窗口：{ex.Message}");
        }
    }

    private void ShowSample(object sender, RoutedEventArgs e)
    {
        if (sample == null)
        {
            sample = new SampleWindow
            {
                Left = Math.Max(SystemParameters.WorkArea.Left, Left - 732),
                Top = Top
            };
            sample.Closed += (_, _) => sample = null;
            sample.Show();
        }
        sample.WindowState = WindowState.Normal;
        var target = VideoWindow.Describe(new WindowInteropHelper(sample).Handle);
        if (target == null)
        {
            ShowError("无法打开示例窗口，请重新打开示例。");
            return;
        }
        Select(target);
        Activate();
    }

    private void SetSource(VideoWindow target)
    {
        selected = target;
        SourceLabel.Text = target.Title;
        SourceButton.ToolTip = target.ToString();
        Capture.IsEnabled = true;
        UpdateFollowControls();
    }

    private void Select(VideoWindow target)
    {
        ClearContext();
        SetSource(target);
        Result.Clear();
        ClearAnswer();
        Notice("已选定窗口。点击「识别字幕」截取当前画面。");
    }

    private void LineChanged(object sender, TextChangedEventArgs e)
    {
        if (operation != null) return;
        ClearContext();
        ClearAnswer();
        EnableStudy();
        Notice(Study.IsEnabled ? "已编辑 · 尚未发送" : "可手动输入或粘贴英文台词。");
    }

    private void EnableStudy()
    {
        Study.IsEnabled = operation == null && !string.IsNullOrWhiteSpace(Result.Text);
        Lookup.IsEnabled = Study.IsEnabled && WordLookup.Candidates(Result.Text).Any();
    }

    private void ChooseWord(object sender, RoutedEventArgs e) => OpenWords();

    private void OpenWords()
    {
        var anchor = Reading?.Lookup ?? Lookup;
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (string word in WordLookup.Candidates(Result.Text))
        {
            var item = new MenuItem { Header = word };
            item.Click += async (_, _) =>
            {
                menu.IsOpen = false;
                await RunAsync(null, study: true, focus: word);
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) return;
        anchor.ContextMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (anchor.ContextMenu == menu) anchor.ContextMenu = null;
        };
        menu.Opened += (_, _) => ((MenuItem)menu.Items[0]).Focus();
        menu.IsOpen = true;
    }

    private void Copy(object sender, RoutedEventArgs e) => CopyNote();

    private void CopyNote()
    {
        if (notes.Length == 0) return;
        try
        {
            writeNotes(notes);
            Notice("已复制原句和讲解。");
        }
        catch (ExternalException) { ShowError("剪贴板正忙，请再试一次。"); }
    }

    private void ClearAnswer(string focus = "")
    {
        if ((Reading?.Lookup ?? Lookup).ContextMenu is { IsOpen: true } menu) menu.IsOpen = false;
        activeWord = focus;
        if (focus.Length == 0) sentenceAnswer = "";
        notes = "";
        CopyNotes.IsEnabled = false;
        AnswerTitle.Text = focus.Length == 0 ? "中文精读" : "本句词义";
        Answer.Document.Blocks.Clear();
        Answer.ScrollToHome();
        if (Reading != null)
        {
            Reading.ShowAnswer(false);
            Reading.Explanation.Document.Blocks.Clear();
            Reading.Explanation.ScrollToHome();
        }
    }

    private async void ReadCaption(object sender, RoutedEventArgs e) => await ReadCaptionAsync();

    internal Task ReadCaptionAsync() => selected == null ? Task.CompletedTask : RunAsync(selected, study: false);

    private void Submit(object sender, RoutedEventArgs e) => SubmitSentence();

    private async void SubmitSentence() => await RunAsync(null, study: true);

    private void Cancel(object sender, RoutedEventArgs e) => CancelOperation();

    private void CancelOperation()
    {
        if (operation == null) return;
        var previous = operation;
        operation = null;
        previous.Cancel();
        ClearAnswer(activeWord);
        SetBusy(false);
        Notice("已取消，可以修改原句后重试。");
    }

    private void SetBusy(bool busy)
    {
        SourceButton.IsEnabled = Sample.IsEnabled = Settings.IsEnabled = !busy;
        Capture.IsEnabled = !busy && selected != null;
        Result.IsReadOnly = busy;
        EnableStudy();
        UpdateFollowControls();
        Study.Visibility = Lookup.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        Stop.Visibility = Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RefreshReading();
    }

    private async Task RunAsync(VideoWindow? target, bool study, string focus = "")
    {
        CancelOperation();
        using var current = new CancellationTokenSource();
        var token = current.Token;
        var service = settings;
        if (target != null) ClearContext();
        operation = current;
        SetBusy(true);
        ClearAnswer(focus);
        bool word = focus.Length > 0;
        var timer = Stopwatch.StartNew();
        string stage = "本地识别英文字幕";
        try
        {
            if (target != null)
            {
                Result.Clear();
                Notice($"正在{stage}…");
                using var capture = new WindowCapture(target);
                var text = await capture.ReadCaptionAsync(token);
                token.ThrowIfCancellationRequested();
                target.Validate();
                if (study && Follow.RecordStudy(target, text) is { } sentence) SelectCaption(sentence);
                else Result.Text = text;
                if (text.Length == 0)
                    throw new StudyException("未找到英文字幕，画面可能受保护。请重试或粘贴台词。");
                Notice($"本地识别完成 · {timer.ElapsedMilliseconds} ms · 未发送");
            }
            if (!study) return;
            if (service == null)
                throw new StudyException("未发送。请等待本机模型就绪或打开「模型设置」后重试。");

            stage = word ? "查词" : "精读";
            var line = Result.Text.Trim();
            Notice(word ? $"正在查阅「{focus}」…" : "正在翻译并分析台词…");
            var answer = await Tutor.ExplainAsync(service, line, token, partial =>
            {
                if (operation != current || token.IsCancellationRequested) return;
                Notice(word ? "正在补充词条…" : "正在生成讲解…");
                DisplayAnswer(partial, word, partial: true);
            }, focus, historyContext ?? "");
            token.ThrowIfCancellationRequested();
            CompleteAnswer(answer, word);
            Notice($"{stage}完成 · Ctrl+Shift+C 复制");
        }
        catch (Exception ex) when (ex is OperationCanceledException or COMException or Win32Exception
                                   or InvalidOperationException or UnauthorizedAccessException or NotSupportedException
                                   or ArgumentException or TimeoutException or StudyException)
        {
            if (token.IsCancellationRequested) return;
            ClearAnswer(focus);
            ShowError(ex switch
            {
                StudyException => ex.Message,
                OperationCanceledException => $"{stage}超时或中断，请稍后重试。",
                TimeoutException => "捕获超时。请还原窗口并检查画面是否受保护。",
                _ => $"{stage}失败：{ex.Message} (0x{ex.HResult:X8})"
            });
        }
        finally
        {
            if (operation == current)
            {
                operation = null;
                SetBusy(false);
            }
        }
    }

    private void DisplayAnswer(string answer, bool word, bool partial = false)
    {
        var lines = answer.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        RenderAnswer(Answer, lines, word, Brushes.Teal, Brushes.SlateGray);
        if (Reading == null || lines.Length == 0 || partial && !answer.Contains('\n')) return;
        Reading.ShowAnswer(true);
        RenderAnswer(Reading.Explanation, lines, word, (Brush)Reading.FindResource("Mint"),
            (Brush)Reading.FindResource("Secondary"));
    }

    private static void RenderAnswer(RichTextBox box, string[] lines, bool word, Brush accent, Brush secondary)
    {
        double scroll = box.VerticalOffset;
        box.Document.Blocks.Clear();
        for (int i = 0; i < lines.Length; i++)
        {
            var text = lines[i].Trim('*', '#', ' ');
            if (word && i == 1) continue;
            string[] fields = text.Split(['｜', '|'], 3, StringSplitOptions.TrimEntries);
            if (word && i == 0 && lines.Length > 1 ||
                !word && i == 1 && fields.Length == 3 && fields[0] is "重点词汇" or "词汇")
            {
                var headword = word ? text : fields[1];
                var gloss = word ? lines[1] : fields[2];
                var entry = new Paragraph(new Run(headword) { FontSize = 21, Foreground = accent, FontWeight = FontWeights.SemiBold })
                    { Margin = new Thickness(0, word ? 0 : 7, 0, 5), LineHeight = 29, Foreground = box.Foreground };
                entry.Inlines.Add(new Run("  " + gloss) { FontSize = 17, FontWeight = FontWeights.Medium });
                box.Document.Blocks.Add(entry);
                continue;
            }
            bool heading = !word && i == 1 && text.IndexOfAny(['｜', '|']) >= 0 ||
                text.TrimEnd('：', ':') is "本句用法" or "搭配与例句" or "词形与用法" or "构词与词源" or "近义与反义" or "同根词"
                    or "其他难词" or "搭配与用法" or "关键结构" or "延伸学习";
            bool form = word && i == 2 && !heading;
            box.Document.Blocks.Add(new Paragraph(new Run(text))
            {
                Margin = new Thickness(0, heading ? 8 : 0, 0, heading ? 2 : 5),
                FontSize = i == 0 ? 20 : form || heading ? 14 : 16,
                LineHeight = i == 0 ? 32 : 25,
                Foreground = heading ? accent : form ? secondary : box.Foreground,
                FontWeight = i == 0 || heading ? FontWeights.SemiBold : FontWeights.Normal
            });
        }
        box.ScrollToVerticalOffset(scroll);
    }

    private void Notice(string message)
    {
        Status.Foreground = Brushes.DarkSlateGray;
        Status.Text = message;
        RefreshReading();
    }

    private void ShowError(string message)
    {
        Status.Foreground = Brushes.Firebrick;
        Status.Text = message;
        RefreshReading();
    }
}
