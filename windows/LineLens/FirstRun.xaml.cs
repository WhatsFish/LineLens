using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LineLens;

internal static class StudyLesson
{
    internal static string Line { get; } = LoadLine();
    internal static string DisplayLine => Line.Replace(", but ", ",\nbut ");

    private static string LoadLine()
    {
        using var stream = typeof(StudyLesson).Assembly.GetManifestResourceStream("LineLens.lesson.json")!;
        using var scene = JsonDocument.Parse(stream);
        return scene.RootElement.GetProperty("line").GetString()!;
    }
}

internal enum SetupStep { Welcome, Model, Local, Memo, Video, Ready }

public partial class FirstRun : UserControl
{
    private readonly MainWindow main;
    private readonly SettingsStore store;
    private MaiMemoSync Memo => main.Memo;
    private ModelSettings? model;
    private bool changing, stopped, compact;
    private CancellationTokenSource? detection;
    private LocalModels[] found = [];
    private int revision;
    private string? videoIssue;
    internal SetupStep Step { get; private set; }
    internal SettingsPage? Editor => EditorHost.Content as SettingsPage;
    internal event Action? Exit;
    internal event Action<ModelSettings?, string[]>? Selected;

    internal FirstRun(MainWindow main, SettingsStore store, ModelSettings? model, SetupStep step)
    {
        InitializeComponent();
        this.main = main;
        this.store = store;
        this.model = model;
        ApplyTheme(main.Answer.DarkTheme);
        Sentence.Text = StudyLesson.DisplayLine;
        foreach (var preset in ModelPreset.All.Where(p => !p.Local))
            Cloud.Children.Add(ProviderButton(preset.Id, preset.Name));
        Memo.Changed += RefreshMemo;
        main.Activated += Activated;
        SizeChanged += (_, _) => Resize();
        void Enter(object sender, RoutedEventArgs args)
        {
            Loaded -= Enter;
            if (stopped) return;
            if (Step == SetupStep.Welcome) ConnectModel.Focus();
            else if (Step == SetupStep.Model && Choices.Visibility == Visibility.Visible) Scan(this, new());
            else if (Step == SetupStep.Memo) CheckMemo();
            else if (Step is SetupStep.Video or SetupStep.Ready) CheckVideo();
        }
        Loaded += Enter;
        Show(step == SetupStep.Local && model != null ? SetupStep.Model : step);
    }

    internal void ApplyTheme(bool dark)
    {
        MaiMemoSettings.ApplyTheme(Resources, dark);
        Resources[typeof(Button)] = main.Resources[typeof(Button)];
        Editor?.ApplyTheme(dark);
    }

    private void Resize()
    {
        compact = ActualHeight is > 0 and < 625;
        int gap = compact ? 10 : 16;
        Body.Margin = new Thickness(30, compact ? 14 : 30, 30, compact ? 14 : 30);
        TitleRow.Orientation = compact ? Orientation.Horizontal : Orientation.Vertical;
        Glyph.FontSize = compact ? 17 : 30;
        Title.FontSize = compact ? 17 : 24;
        Title.Margin = compact ? new Thickness(9, 0, 0, 0) : new Thickness(0, 10, 0, 0);
        Subtitle.Margin = new Thickness(0, compact ? 6 : 10, 0, compact ? 12 : 20);
        Detected.Margin = new Thickness(0, gap - 4, 0, 0);
        KeyTitle.Margin = new Thickness(0, gap + 4, 0, gap - 4);
        Manual.Margin = new Thickness(0, gap - 4, 0, 0);
        foreach (Button button in Cloud.Children.OfType<Button>().Concat(Detected.Children.OfType<Button>()))
            button.Height = compact ? 35 : 40;
    }

    private void BuildProgress()
    {
        Progress.Children.Clear();
        Progress.ColumnDefinitions.Clear();
        string[] steps = ["欢迎", "AI 精读", "墨墨", "视频取句", "完成"];
        int index = Step == SetupStep.Model ? 1 : (int)Step - 1;
        void Add(FrameworkElement element, GridLength width)
        {
            Grid.SetColumn(element, Progress.ColumnDefinitions.Count);
            Progress.ColumnDefinitions.Add(new() { Width = width });
            Progress.Children.Add(element);
        }
        for (int i = 0; i < steps.Length; i++)
        {
            if (i > 0)
            {
                var rule = new Border { Height = 1, Margin = new Thickness(8, 0, 8, 0) };
                rule.SetResourceReference(BackgroundProperty, "Divider");
                Add(rule, new GridLength(1, GridUnitType.Star));
            }
            if (i == index)
            {
                var dot = new Border { Width = 7, Height = 7, CornerRadius = new(4), Margin = new Thickness(0, 0, 4, 0) };
                dot.SetResourceReference(BackgroundProperty, "Accent");
                Add(dot, GridLength.Auto);
            }
            var label = new TextBlock { Text = steps[i], FontSize = 12, FontWeight = i == index ? FontWeights.Bold : FontWeights.Normal };
            label.SetResourceReference(ForegroundProperty, i == index ? "Ink" : "Secondary");
            Add(label, GridLength.Auto);
        }
    }

    private void ResetPage()
    {
        revision++;
        detection?.Cancel();
        Editor?.Dispose();
        EditorHost.Content = null;
        Token.Clear();
        Scroll.ScrollToTop();
        Error.Visibility = Choices.Visibility = Change.Visibility = Verified.Visibility = MemoPanel.Visibility =
            Ready.Visibility = Status.Visibility = Visibility.Collapsed;
        Actions.IsEnabled = true;
        Next.IsEnabled = true;
        Next.IsDefault = ConnectModel.IsDefault = false;
    }

    internal void Stop()
    {
        stopped = true;
        Memo.Changed -= RefreshMemo;
        main.Activated -= Activated;
        ResetPage();
    }

    private void Head(string icon, string title, string subtitle)
    {
        Heading.Visibility = Visibility.Visible;
        Sparkle.Visibility = icon == "" ? Visibility.Visible : Visibility.Collapsed;
        Glyph.Visibility = icon == "" ? Visibility.Collapsed : Visibility.Visible;
        Glyph.Text = icon;
        Title.Text = title;
        Subtitle.Text = subtitle;
    }

    private void Buttons(string? primary = "下一步", string? skip = null)
    {
        Next.Content = primary;
        Next.Visibility = primary == null ? Visibility.Collapsed : Visibility.Visible;
        Next.IsDefault = primary != null;
        Skip.Content = skip;
        Skip.Visibility = skip == null ? Visibility.Collapsed : Visibility.Visible;
        Skip.Margin = new Thickness(0, 0, primary == null ? 0 : 18, 0);
        Skip.SetResourceReference(ForegroundProperty, primary == null ? "Secondary" : "Ink");
    }

    private void Show(SetupStep step)
    {
        Step = step;
        ResetPage();
        Welcome.Visibility = step == SetupStep.Welcome ? Visibility.Visible : Visibility.Collapsed;
        Flow.Visibility = step == SetupStep.Welcome ? Visibility.Collapsed : Visibility.Visible;
        if (step == SetupStep.Welcome)
        {
            ReturnHome.Content = model == null ? "稍后设置" : "返回主页";
            ConnectModel.IsDefault = true;
            ConnectModel.Focus();
            return;
        }
        BuildProgress();
        Buttons();
        switch (step)
        {
            case SetupStep.Model when model != null && !changing:
                Head("\uE73E", "已选择 AI 精读", model.Model);
                Change.Visibility = Visibility.Visible;
                break;
            case SetupStep.Model:
                Head("", "连接 AI 模型", "优先使用本机已运行的模型，或选择服务商填写 API Key。");
                Choices.Visibility = Visibility.Visible;
                Buttons(null, "跳过 AI，使用本地查词");
                if (IsLoaded) Scan(this, new());
                break;
            case SetupStep.Local:
                Head("\uE82D", "使用本地查词", "词典已内置。点英文单词就能查释义、听发音和收藏。以后可以在设置中连接 AI，开启语境分析和自动提取。");
                break;
            case SetupStep.Memo:
                Automatic.IsChecked = true;
                RefreshMemo();
                if (IsLoaded) CheckMemo();
                break;
            case SetupStep.Video:
            case SetupStep.Ready:
                if (IsLoaded) CheckVideo();
                break;
        }
    }

    private void Fail(string message)
    {
        Error.Text = message;
        Error.Visibility = Visibility.Visible;
    }

    private void Go(SetupStep step)
    {
        try { store.Remember(step); }
        catch (StudyException ex) { Fail(ex.Message); return; }
        Show(step);
    }

    private void Start(object sender, RoutedEventArgs e) => Go(SetupStep.Model);
    private void GoBack(object sender, RoutedEventArgs e) => Back();
    private void ChangeModel(object sender, RoutedEventArgs e) { changing = true; Show(SetupStep.Model); }

    internal void Back()
    {
        if (!Actions.IsEnabled || stopped || Manual.ContextMenu?.IsOpen == true) return;
        if (Step == SetupStep.Welcome) { Exit?.Invoke(); return; }
        if (Step == SetupStep.Model && (Editor != null || changing || Verified.IsVisible))
        {
            if (Editor == null) changing = false;
            Show(SetupStep.Model);
            return;
        }
        Go(Step switch
        {
            SetupStep.Model => SetupStep.Welcome,
            SetupStep.Local => SetupStep.Model,
            SetupStep.Memo => model == null ? SetupStep.Local : SetupStep.Model,
            SetupStep.Video => SetupStep.Memo,
            _ => SetupStep.Video
        });
    }

    private bool ChooseLocal()
    {
        try
        {
            var saved = store.Read();
            if (!saved.LocalOnly) store.Write(saved with { LocalOnly = true });
            model = null;
            changing = false;
            Selected?.Invoke(null, []);
            return true;
        }
        catch (StudyException ex) { Fail(ex.Message); return false; }
    }

    private void Finish(object sender, RoutedEventArgs e)
    {
        if (Step == SetupStep.Welcome && model == null && !ChooseLocal()) return;
        try { store.Remember(SetupStep.Welcome); }
        catch (StudyException ex) { Fail(ex.Message); return; }
        Exit?.Invoke();
    }

    private void SkipStep(object sender, RoutedEventArgs e)
    {
        if (Step == SetupStep.Model)
        {
            if (ChooseLocal()) Go(SetupStep.Local);
        }
        else Go(Step == SetupStep.Memo ? SetupStep.Video : SetupStep.Ready);
    }

    private async void Continue(object sender, RoutedEventArgs e)
    {
        if (!Next.IsEnabled || stopped) return;
        switch (Step)
        {
            case SetupStep.Model:
            case SetupStep.Local:
                Go(SetupStep.Memo);
                break;
            case SetupStep.Memo:
                if (Memo.ReadFailed) { await Memo.CheckAccessAsync(interactive: true); return; }
                if (!Memo.Connected && !await Memo.ConnectAsync(Token.Password, Automatic.IsChecked == true)) return;
                if (!stopped && Step == SetupStep.Memo) Go(SetupStep.Video);
                break;
            case SetupStep.Video:
                if (videoIssue != null) CheckVideo();
                else Go(SetupStep.Ready);
                break;
            case SetupStep.Ready:
                Finish(sender, e);
                break;
        }
    }

    private async void Scan(object sender, RoutedEventArgs e)
    {
        detection?.Cancel();
        using var request = detection = new();
        Detect.IsEnabled = false;
        Detect.Content = "检测中…";
        EmptyList.Visibility = Visibility.Collapsed;
        try
        {
            found = await LocalModels.DiscoverAsync(main.SettingsTransport, request.Token);
            Detected.Children.Clear();
            foreach (var service in found)
            {
                var profile = service.Profile;
                string name = ModelPreset.Resolve(profile.Provider, profile.PresetId)?.Name ?? "Magpie";
                Detected.Children.Add(ProviderButton(profile.ServiceId, name, service));
            }
            EmptyList.Visibility = found.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Detect.Content = "重新检测";
            Detect.IsEnabled = true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally { if (detection == request) detection = null; }
    }

    private Button ProviderButton(string id, string name, LocalModels? service = null)
    {
        var row = new DockPanel();
        row.Children.Add(new Border { Background = Brushes.White, CornerRadius = new(6), Padding = new Thickness(3),
            Width = 23, Height = 23, Margin = new Thickness(0, 0, 9, 0), Child = new Image { Source = SettingsPage.ProviderIcon(id) } });
        if (service != null)
        {
            var status = new TextBlock { Text = $"✓  已检测到 · {service.Ids.Length} 个模型   ›", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            status.SetResourceReference(ForegroundProperty, "Accent");
            DockPanel.SetDock(status, Dock.Right);
            row.Children.Add(status);
        }
        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var button = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(service == null ? 4 : 0, 4, service == null ? 4 : 0, 4), Height = compact ? 35 : 40 };
        button.Click += (_, _) => Edit(id);
        return button;
    }

    private void OpenManual(object sender, RoutedEventArgs e)
    {
        var menu = Manual.ContextMenu = new ContextMenu { PlacementTarget = Manual, Placement = PlacementMode.Bottom };
        void Add(string id, string name)
        {
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => Edit(id);
            menu.Items.Add(item);
        }
        Add("magpie", "Magpie");
        foreach (var preset in ModelPreset.All.Where(p => p.Local)) Add(preset.Id, preset.Name);
        menu.Items.Add(new Separator());
        Add("custom", "自定义接口");
        menu.IsOpen = true;
    }

    private void Edit(string id)
    {
        var page = new SettingsPage(store, null, transport: main.SettingsTransport, nearby: found);
        try { page.BeginSetup(id); }
        catch (StudyException ex) { page.Dispose(); Fail(ex.Message); return; }
        ResetPage();
        Heading.Visibility = Visibility.Collapsed;
        page.ApplyTheme(main.Answer.DarkTheme);
        page.Resources[typeof(Button)] = main.Resources[typeof(Button)];
        page.Saved += () =>
        {
            model = page.Value!;
            changing = false;
            Selected?.Invoke(model, page.Models);
            ResetPage();
            Head("\uE73E", "AI 已连接", $"以下是 {model.Model} 对测试台词的解读。");
            Verified.Visibility = Visibility.Visible;
            var card = page.FirstLesson!;
            Translation.Text = card.Translation;
            Topics.Children.Clear();
            foreach (var topic in card.Topics)
            {
                var row = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, compact ? 7 : 12, 0, 0) };
                var label = new System.Windows.Documents.Run(topic.Label) { FontWeight = FontWeights.Bold };
                label.SetResourceReference(ForegroundProperty, "Accent");
                row.Inlines.Add(label);
                row.Inlines.Add("   " + topic.Meaning);
                Topics.Children.Add(row);
                if (topic == card.Selected && (card.Sections.FirstOrDefault(s => s.Title == "本句用法") ?? card.Sections.FirstOrDefault()) is { } section)
                    foreach (string text in section.Rows)
                        Topics.Children.Add(new TextBlock { Style = (Style)Resources["Note"], Text = text.Replace("**", ""), Margin = new Thickness(0, 8, 0, 0) });
            }
            Buttons();
        };
        EditorHost.Content = page;
    }

    private async void CheckMemo() => await Memo.CheckAccessAsync();
    private void TokenChanged(object sender, RoutedEventArgs e)
    {
        if (Step != SetupStep.Memo) return;
        Hint.Visibility = Token.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!Memo.ReadFailed && !Memo.Connected)
            Next.IsEnabled = !Memo.Busy && !string.IsNullOrWhiteSpace(Token.Password);
    }

    private async void ToggleAutomatic(object sender, RoutedEventArgs e)
    {
        if (Memo.Connected || Memo.Expired) await Memo.SetAutomaticAsync(Automatic.IsChecked == true);
    }

    private void OpenToken(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(MaiMemoSettings.TokenUrl) { UseShellExecute = true }); }
        catch (Win32Exception) { Fail("无法打开浏览器，请前往墨墨开放平台获取个人令牌。"); }
    }

    private void RefreshMemo()
    {
        if (Step != SetupStep.Memo) return;
        Actions.IsEnabled = Token.IsEnabled = !Memo.Verifying;
        MemoPanel.Visibility = Memo.ReadFailed ? Visibility.Collapsed : Visibility.Visible;
        Status.Visibility = Visibility.Visible;
        if (Memo.ReadFailed)
        {
            Head("\uE72E", "墨墨同步已暂停", MaiMemoSync.PausedMessage);
            Status.Text = !Memo.PreferenceKnown || Memo.Message != MaiMemoSync.PausedMessage ? Memo.Message :
                Memo.PreferAutomatic ? "读取后会恢复自动同步。" : "自动同步已关闭，读取后可手动同步。";
            Buttons("重试读取", "稍后处理");
            Next.IsEnabled = !Memo.Busy;
            return;
        }
        Head("\uE734", Memo.Connected ? "已连接墨墨背单词" : "连接墨墨背单词",
            Memo.Connected ? "已保存个人令牌，可以继续设置。" : "将收藏加入墨墨学习计划。跳过后，收藏仍保存在本机。");
        Login.Visibility = Memo.Connected ? Visibility.Collapsed : Visibility.Visible;
        Instruction.Text = Memo.Expired ? "请粘贴同一墨墨账号的新令牌。" :
            "令牌验证后由当前 Windows 用户加密保护。请在墨墨 App 里开启自动同步。";
        if (Memo.Connected || Memo.Expired) Automatic.IsChecked = Memo.PreferAutomatic;
        Automatic.IsEnabled = !Memo.Verifying && (!Memo.Busy || Memo.Automatic);
        Status.Text = Memo.Connected && Memo.Message == "已连接墨墨。" ? "" : Memo.Message;
        Next.IsEnabled = true;
        if (Memo.Connected) Buttons();
        else Buttons(Memo.Verifying ? "正在验证…" : "验证并继续", "跳过");
        TokenChanged(this, new());
    }

    private void Activated(object? sender, EventArgs e)
    {
        if (Step is SetupStep.Video or SetupStep.Ready) CheckVideo();
    }

    private async void CheckVideo()
    {
        int current = ++revision;
        Actions.IsEnabled = false;
        Ready.Visibility = Visibility.Collapsed;
        Head("\uE737", "视频取句", "正在检测窗口取帧和字幕识别组件…");
        var issue = await main.VideoCheck(main.Follow.UseSystemOcr);
        if (current != revision) return;
        Actions.IsEnabled = true;
        videoIssue = issue;
        if (Step == SetupStep.Video)
        {
            if (issue == null)
            {
                Head("\uE73E", "视频取句组件已就绪", "窗口取帧和字幕识别组件可用。截图在本机处理，受保护的视频可能无法取帧。");
                Buttons();
            }
            else
            {
                Head("\uE737", "准备视频取句", issue);
                Buttons("重新检测", "跳过");
            }
            return;
        }
        Buttons("开始使用");
        Ready.Children.Clear();
        Ready.Visibility = Visibility.Visible;
        // A selected profile without consent still opens reading and asks before sending.
        bool local = model == null;
        if (issue == null && main.Bindings is { StudyError: 0 } keys)
        {
            Head("\uE73E", "准备就绪", "打开视频，暂停在想学的台词上，试试下面的快捷键。");
            Row(local ? "暂停查词" : "暂停精读", keys.Study.ToString());
            Row("开始或停止跟看", keys.FollowError == 0 ? keys.Follow.ToString() : "快捷键冲突");
            Row("开启或关闭中文字幕遮挡", keys.MaskError == 0 ? keys.Mask.ToString() : "快捷键冲突");
        }
        else
        {
            Head("\uE73E", "准备就绪", "先从一句英文开始。你可以随时在设置里检查视频取句和快捷键。");
            Row("▤   在主页粘贴英文台词");
            Row(local ? "▥   点单词查释义、听发音" : "✦   点「精读整句」查看语境讲解");
            Row(Memo.Connected ? "☆   收藏生词，在单词本里同步到墨墨" : "☆   收藏生词，在单词本里复习");
        }
    }

    private void Row(string text, string? key = null)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        if (key != null)
        {
            var badge = new Border { Padding = new Thickness(10, 6, 10, 6), CornerRadius = new(6),
                Child = new TextBlock { Text = key, FontWeight = FontWeights.Bold } };
            badge.SetResourceReference(BackgroundProperty, "ButtonSurface");
            DockPanel.SetDock(badge, Dock.Right);
            row.Children.Add(badge);
        }
        row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        Ready.Children.Add(row);
    }
}
