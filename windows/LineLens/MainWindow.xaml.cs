using System.ComponentModel;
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
    private readonly Func<IReadOnlyList<VideoWindow>> availableWindows;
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
        Action<string>? writeNotes = null, Func<IReadOnlyList<VideoWindow>>? availableWindows = null)
    {
        this.store = store;
        this.foreground = foreground;
        this.availableWindows = availableWindows ?? VideoWindow.Available;
        this.writeNotes = writeNotes ?? Clipboard.SetText;
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        SizeChanged += (_, e) => Result.MaxLines = e.NewSize.Height < 680 ? 3 : 5;
        ResetWindowMenu();
        StudyKey.Visibility = FollowKey.Visibility = Visibility.Collapsed;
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
        UpdateFollowControls();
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
        ModelName.Text = "正在连接 Magpie…";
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
            ModelName.Text = "连接模型";
            ConnectionError.Text = $"Magpie 未连接。{ex.Message}";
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
        ShortcutLabel.Text = alternate ? "Shift+Ctrl+Alt+L" : "Ctrl+Alt+L";
        StudyKey.Visibility = error == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShortcutError.Visibility = error == 0 ? Visibility.Collapsed : Visibility.Visible;
        Placeholder.Text = error == 0 ? $"粘贴英文台词，或在视频窗口按 {ShortcutLabel.Text}"
            : "粘贴英文台词，或点「本地取句」识别字幕";
        if (error != 0)
            ShortcutError.Text = error == 1409 ? "快捷键已占用，请用「本地取句」" : $"快捷键不可用（{error}）";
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
            else if ((Reading?.Previous ?? Previous).ContextMenu is { IsOpen: true } previous) previous.IsOpen = false;
            else if (SourceButton.ContextMenu.IsOpen) SourceButton.ContextMenu.IsOpen = false;
            else if (FollowToggle.ContextMenu is { IsOpen: true } picker) picker.IsOpen = false;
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
        if (key == Key.Enter && modifiers == ModifierKeys.Control)
        {
            if (Study.IsEnabled) SubmitSentence();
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
            Notice(settings == null ? "已清除设置，仅本地识别。" : "已启用模型，未发送台词。");
        }
        finally { configuring = false; }
    }

    private void UpdateModel()
    {
        ConnectionError.Visibility = Visibility.Collapsed;
        string provider = settings?.Provider == Provider.Custom ? "兼容服务" : settings?.Provider.ToString() ?? "";
        ModelName.Text = settings?.Model ?? "连接模型";
        ModelButton.ToolTip = settings == null ? "打开模型设置" : $"{provider} · {settings.Model}";
        UpdatePrivacy();
        if (operation != null) return;
        ClearAnswer();
    }

    private void OpenLocal(object sender, RoutedEventArgs e)
    {
        SourceButton.ContextMenu.PlacementTarget = SourceButton;
        SourceButton.ContextMenu.IsOpen = true;
    }

    private void CloseLocal(object sender, RoutedEventArgs e) => ResetWindowMenu();

    private void ResetWindowMenu()
    {
        ChooseWindow.Items.Clear();
        ChooseWindow.Items.Add(new MenuItem { Header = "正在查找窗口…", IsEnabled = false });
    }

    private void ChooseSource(object sender, RoutedEventArgs e) => PopulateWindows(ChooseWindow.Items, Select);

    private void PopulateWindows(ItemCollection items, Action<VideoWindow> choose)
    {
        items.Clear();
        try
        {
            IEnumerable<VideoWindow> windows = availableWindows();
            // The system picker excludes our process, including the built-in sample.
            if (sample != null && VideoWindow.Describe(new WindowInteropHelper(sample).Handle) is { } example)
                windows = windows.Prepend(example);
            foreach (var window in windows)
            {
                var label = new TextBlock { Text = window.Title, MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis };
                var item = new MenuItem { Header = label, ToolTip = window.ToString(), InputGestureText = window == selected ? "上次选择" : "" };
                item.Click += (_, _) => choose(window);
                items.Add(item);
            }
            if (items.Count == 0)
                items.Add(new MenuItem { Header = "请先打开或还原视频窗口。", IsEnabled = false });
        }
        catch (Win32Exception ex)
        {
            items.Add(new MenuItem { Header = $"无法列出窗口：{ex.Message}", IsEnabled = false });
        }
    }

    private void FillExample(object sender, RoutedEventArgs e)
    {
        Result.Text = "I am asking you to take a few ounces of lukewarm coffee";
        Result.Focus();
        Result.CaretIndex = Result.Text.Length;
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
        Capture.ToolTip = target.ToString();
        Capture.Visibility = Visibility.Visible;
        Capture.IsEnabled = true;
        UpdateFollowControls();
    }

    private void Select(VideoWindow target)
    {
        if (historyContext != null) ClearAnswer();
        ClearContext();
        SetSource(target);
        Notice("已选择窗口。点「本地取句」中的「识别字幕」即可取句。");
    }

    private void LineChanged(object sender, TextChangedEventArgs e)
    {
        Placeholder.Visibility = Result.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (operation != null) return;
        ClearContext();
        ClearAnswer();
        Notice("");
    }

    private void UpdateActions()
    {
        bool idle = operation == null;
        bool hasLine = !string.IsNullOrWhiteSpace(Result.Text);
        bool canRestore = activeWord.Length > 0 && sentenceAnswer.Length > 0;
        Study.IsEnabled = idle && hasLine && sentenceAnswer.Length == 0;
        Study.Visibility = sentenceAnswer.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Lookup.IsEnabled = idle && hasLine && WordLookup.Candidates(Result.Text).Any();
        Lookup.Visibility = Lookup.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        TryLine.Visibility = hasLine ? Visibility.Collapsed : Visibility.Visible;
        Back.Visibility = canRestore ? Visibility.Visible : Visibility.Collapsed;
        Retry.Visibility = activeWord.Length > 0 && notes.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        CopyNotes.IsEnabled = idle && notes.Length > 0;
        CopyNotes.Visibility = CopyNotes.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        Guide.Visibility = idle && notes.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Answer.Visibility = Answer.Document.Blocks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RetryWord(object sender, RoutedEventArgs e) => await RunAsync(null, study: true, focus: activeWord);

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
            Notice("已复制原句和讲解。", showOnHome: false);
        }
        catch (ExternalException) { ShowError("剪贴板正忙，请再试一次。"); }
        if (Reading == null)
        {
            Feedback.Visibility = Visibility.Collapsed;
            CopyStatus.Foreground = Status.Foreground;
            CopyStatus.Text = Status.Text;
        }
    }

    private void ClearAnswer(string focus = "")
    {
        if ((Reading?.Lookup ?? Lookup).ContextMenu is { IsOpen: true } menu) menu.IsOpen = false;
        activeWord = focus;
        if (focus.Length == 0) sentenceAnswer = "";
        notes = "";
        CopyStatus.Text = "";
        Answer.Document.Blocks.Clear();
        Page.ScrollToTop();
        UpdateActions();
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
        SourceButton.IsEnabled = Sample.IsEnabled = Settings.IsEnabled = ModelButton.IsEnabled = !busy;
        Capture.IsEnabled = !busy && selected != null;
        Result.IsReadOnly = busy;
        ContextActions.IsEnabled = !busy;
        Actions.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        UpdateActions();
        UpdateFollowControls();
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
                Notice("已在本机识别，未发送台词。");
            }
            if (!study) return;
            if (service == null)
                throw new StudyException("未发送。请先连接模型，再重试。");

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
            Notice($"{stage}完成", showOnHome: false);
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
        RenderAnswer(Answer, lines, word, (Brush)FindResource("Accent"), (Brush)FindResource("Secondary"),
            (FontFamily)FindResource("Serif"));
        Answer.Visibility = Visibility.Visible;
        if (Reading == null || lines.Length == 0 || partial && !answer.Contains('\n')) return;
        Reading.ShowAnswer(true);
        RenderAnswer(Reading.Explanation, lines, word, (Brush)Reading.FindResource("Mint"),
            (Brush)Reading.FindResource("Secondary"));
    }

    private static void RenderAnswer(RichTextBox box, string[] lines, bool word, Brush accent, Brush secondary,
        FontFamily? serif = null)
    {
        double scroll = box.VerticalOffset;
        box.Document.Blocks.Clear();
        for (int i = 0; i < lines.Length; i++)
        {
            var text = lines[i].Trim('*', '#', ' ');
            string[] fields = text.Split(['｜', '|'], 3, StringSplitOptions.TrimEntries);
            if (serif != null && (word && i == 0 || !word && i == 1 && fields.Length >= 2))
            {
                if (!word)
                    box.Document.Blocks.Add(new Paragraph(new Run(fields[0]))
                    {
                        FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = accent,
                        Margin = new Thickness(0, 9, 0, 4)
                    });
                var entry = new Paragraph(new Run(word ? text : fields[1])
                    { FontFamily = serif, FontWeight = FontWeights.SemiBold, FontSize = word ? 24 : 21 })
                    { Margin = new Thickness(0, 0, 0, 6), LineHeight = 30 };
                if (!word && fields.Length == 3)
                    entry.Inlines.Add(new Run("  " + fields[2]) { FontSize = 17, FontWeight = FontWeights.Medium });
                box.Document.Blocks.Add(entry);
                continue;
            }
            if (serif != null && word && i == 1)
            {
                box.Document.Blocks.Add(new Paragraph(new Run(text))
                {
                    FontSize = 19, FontWeight = FontWeights.SemiBold, LineHeight = 27, Margin = new Thickness(0, 0, 0, 5)
                });
                continue;
            }
            if (word && i == 1) continue;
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

    private void Notice(string message, bool showOnHome = true)
    {
        Feedback.Visibility = showOnHome && message.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        Status.Foreground = (Brush)FindResource("Secondary");
        Status.Text = message;
        RefreshReading();
    }

    private void ShowError(string message)
    {
        Feedback.Visibility = Visibility.Visible;
        Status.Foreground = Brushes.Firebrick;
        Status.Text = message;
        RefreshReading();
    }
}
