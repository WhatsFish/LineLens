using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    internal VideoBindings? Bindings { get; private set; }
    internal StandbyWindow? Standby { get; private set; }
    private bool standbyHidden;
    private CancellationTokenSource? operation;
    private bool settingCaption;
    private CancellationTokenSource? discovery;
    private LocalModels[] nearby = [];
    private string[] models = [];
    internal SettingsPage? Preferences => SettingsHost.Content as SettingsPage;
    internal System.Net.Http.HttpClient? SettingsTransport { get; init; }
    internal FirstRun? Tour => TourHost.Content as FirstRun;
    internal OfflineLesson? Preview => LessonHost.Content as OfflineLesson;
    private bool Configuring => Preferences != null || Tour != null || Preview != null;
    private bool LocalMode => PermissionCandidate() == null;
    private UIElement? settingsOrigin;
    internal Func<bool, Task<string?>> VideoCheck { get; init; } = CaptionOcr.VideoIssueAsync;
    private double readingOffset;
    private bool quitting;
    private AppUpdates? updates;
    internal TrayIcon? Tray { get; private set; }
    private bool showTray;
    internal StudyTimings Timings { get; } = new();

    [STAThread]
    public static void Main() => new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }.Run(new MainWindow());

    private static readonly string UserFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LineLens");
    internal Notebook Book { get; }
    internal MaiMemoSync Memo { get; }
    private NotebookWindow? notebookWindow;
    private bool returnToNotebook;

    public MainWindow() : this(SettingsStore.ForUser(), VideoWindow.Foreground,
        dataFolder: UserFolder)
    {
        StartOnboarding();
        EnableTray();
        EnableUpdates(AppUpdates.Create(UserFolder));
    }

    internal void EnableUpdates(AppUpdates service)
    {
        updates = service;
        service.Changed += () =>
        {
            SettingsLabel.Text = service.Available == null ? "设置" : "有更新";
            Settings.ToolTip = service.Available == null ? null : $"设置 · 查看 LineLens {service.Available.Version}";
        };
        async void CheckOnce(object? sender, EventArgs args)
        {
            ContentRendered -= CheckOnce;
            if (!service.Automatic) return;
            try { await service.CheckAsync(); }
            catch (Exception ex) when (AppUpdates.IsFailure(ex))
            {
                System.Diagnostics.Trace.WriteLine($"Update check: {ex.GetType().Name}");
            }
        }
        ContentRendered += CheckOnce;
    }

    internal void EnsureIdleForUpdate()
    {
        if (quitting || Follow.Live || Follow.MaskTarget != null || FollowPanel != null || Reading != null || operation != null ||
            Follow.Learning.Busy || Follow.Learning.PendingCount > 0 || notebookWindow != null || Book.Busy || Memo.Busy)
            throw new InvalidDataException("请先结束跟看、字幕遮挡和精读、关闭单词本，并等待保存与同步完成。");
    }

    internal void EnableTray()
    {
        showTray = store.TrayVisible;
        Application.Current.SessionEnding += SessionEnding;
        Loaded += (_, _) =>
        {
            Tray ??= new TrayIcon((HwndSource)PresentationSource.FromVisual(this),
            RestoreWindow, Quit, () =>
            {
                if (!IsVisible) RestoreWindow();
                ShowError("无法显示托盘图标，关闭主窗口将退出 LineLens。");
            }, PopulateMaskMenu, () =>
            {
                RestoreWindow();
                if (!Configuring && operation == null) ShowTour(SetupStep.Welcome);
            });
            RefreshTray();
        };
        IsVisibleChanged += (_, _) => RefreshTray();
        StateChanged += (_, _) => RefreshTray();
        Follow.Changed += RefreshTray;
        Follow.MaskChanged += RefreshTray;
    }

    internal void UpdateTrayPreference()
    {
        showTray = store.TrayVisible;
        RefreshTray();
    }

    private void RefreshTray() => Tray?.SetVisible(showTray || !IsVisible ||
        WindowState == WindowState.Minimized || Follow.Live || Follow.MaskTarget != null);

    private void SessionEnding(object sender, SessionEndingCancelEventArgs e) => quitting = true;

    private void Quit()
    {
        quitting = true;
        Close();
    }

    private void RestoreWindow()
    {
        if (quitting) return;
        Standby?.Hide();
        if (!Configuring) CloseReading();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        Activate();
    }

    internal MainWindow(SettingsStore store, Func<VideoWindow?>? foreground, string? magpieAddress = null,
        Action<string>? writeNotes = null, Func<IReadOnlyList<VideoWindow>>? availableWindows = null,
        string? dataFolder = null, Func<VideoChord, Action, IDisposable>? register = null, FollowSession? follow = null,
        System.Net.Http.HttpMessageHandler? memoHandler = null)
    {
        Follow = follow ?? new FollowSession(dataFolder: dataFolder);
        Book = new Notebook(dataFolder == null ? null : Path.Combine(dataFolder, "Notebook.sqlite"));
        Memo = new MaiMemoSync(Book, dataFolder, memoHandler);
        async void ResumeMemo(object? sender, EventArgs args)
        {
            if (IsLoaded) await Memo.OnActivatedAsync();
        }
        if (Application.Current is { } app)
        {
            app.Activated += ResumeMemo;
            Closed += (_, _) => app.Activated -= ResumeMemo;
        }
        Closed += (_, _) => Memo.Dispose();
        Loaded += async (_, _) =>
        {
            Memo.StartRecovery();
            try { await Book.InitializeAsync(); }
            catch (StudyException ex) { ShowError(ex.Message); }
        };
        this.store = store;
        this.foreground = foreground;
        this.availableWindows = availableWindows ?? VideoWindow.Available;
        this.writeNotes = writeNotes ?? Clipboard.SetText;
        InitializeComponent();
        BindPermission(Permission);
        KeyDown += (_, e) =>
        {
            // Let an open ComboBox consume Escape before navigating back.
            if (Configuring && e.Key == Key.Escape && !e.IsRepeat)
            {
                e.Handled = true;
                if (Tour != null) Tour.Back();
                else BackFromSettings(this, e);
            }
        };
        var theme = new Windows.UI.ViewManagement.UISettings();
        void RefreshTheme() => ApplyTheme(theme.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background).R < 128);
        void ColorsChanged(Windows.UI.ViewManagement.UISettings sender, object args) => Dispatcher.InvokeAsync(RefreshTheme);
        RefreshTheme();
        SourceInitialized += (_, _) => ApplyCaption();
        theme.ColorValuesChanged += ColorsChanged;
        Closed += (_, _) => theme.ColorValuesChanged -= ColorsChanged;
        SourceLine.Lookup += LookupWord;
        BindCard(Answer);
        Book.Changed += UpdateExample;
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        SizeChanged += (_, e) => Result.MaxLines = e.NewSize.Height < 680 ? 3 : 5;
        ResetWindowMenu();
        StudyKey.Visibility = FollowKey.Visibility = Visibility.Collapsed;
        try
        {
            var saved = store.Read();
            settings = saved.Active;
            if (!saved.LocalOnly && (magpieAddress == null || !store.Exists))
            {
                async void DiscoverOnce(object sender, RoutedEventArgs e)
                {
                    Loaded -= DiscoverOnce;
                    if (Tour != null) return;
                    if (magpieAddress != null) await DiscoverAsync(magpieAddress);
                    else await DiscoverLocalAsync();
                }
                Loaded += DiscoverOnce;
            }
        }
        catch (StudyException ex) { ShowError(ex.Message); }
        UpdateModel();
        Follow.MaskChanged += () =>
        {
            MaskToggle.Content = Follow.MaskTarget == null ? "遮中文 · 选择窗口" : "停止遮挡";
            UpdateStandby();
        };
        Follow.MaskFailed += message =>
        {
            if (Standby is { IsVisible: true } bar) bar.ShowNotice(message);
            else ShowError(message);
        };
        Follow.Changed += () =>
        {
            if (!Follow.Live && historyContext != null) CancelOperation();
            UpdateFollowControls();
        };
        Activated += (_, _) => { if (FollowPanel != null) FollowPanel.Topmost = false; };
        Deactivated += (_, _) => { if (!Configuring && FollowPanel != null) FollowPanel.Topmost = true; };
        if (foreground != null) SourceInitialized += (_, _) =>
        {
            Bindings = new VideoBindings(dataFolder, register ?? ((chord, action) =>
                new StudyShortcut((HwndSource)PresentationSource.FromVisual(this), chord, action)),
                () => OnShortcut(foreground), () => OnFollowShortcut(Follow.Live ? null : foreground.Invoke()), OnMaskShortcut);
            try { Bindings.Start(); }
            catch (StudyException ex) { ShowError(ex.Message); }
            UpdateShortcuts();
        };
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && Reading == null && FollowPanel == null) standbyHidden = false;
            Dispatcher.InvokeAsync(UpdateStandby);
        };
        IsVisibleChanged += (_, _) => Dispatcher.InvokeAsync(UpdateStandby);
        Closed += (_, _) => sample?.Close();
    }

    internal void ApplyTheme(bool dark)
    {
        ApplyPalette(Resources, dark);
        notebookWindow?.ApplyTheme(dark);
        Answer.DarkTheme = dark;
        Tour?.ApplyTheme(dark);
        if (Preview != null) Preview.Card.DarkTheme = dark;
        Preferences?.ApplyTheme(dark);
        ApplyCaption();
    }

    internal static void ApplyPalette(ResourceDictionary resources, bool dark)
    {
        resources["Paper"] = dark ? new SolidColorBrush(Color.FromRgb(41, 48, 59)) : Brushes.White;
        resources["Ink"] = dark ? Brushes.WhiteSmoke : new SolidColorBrush(Color.FromRgb(37, 38, 38));
        resources["Secondary"] = dark ? Brushes.LightGray : new SolidColorBrush(Color.FromRgb(97, 105, 107));
        resources["Accent"] = dark ? Brushes.Turquoise : new SolidColorBrush(Color.FromRgb(6, 110, 105));
        resources["Divider"] = dark ? Brushes.DimGray : new SolidColorBrush(Color.FromRgb(226, 229, 229));
        resources["LineSurface"] = dark ? new SolidColorBrush(Color.FromRgb(46, 64, 73)) : new SolidColorBrush(Color.FromRgb(233, 244, 243));
        resources["ButtonSurface"] = dark ? new SolidColorBrush(Color.FromRgb(59, 65, 75)) : new SolidColorBrush(Color.FromRgb(239, 239, 239));
        resources["Warning"] = dark ? Brushes.LightSalmon : Brushes.Firebrick;
    }

    private void ApplyCaption()
    {
        if (PresentationSource.FromVisual(this) is not HwndSource source) return;
        const int immersiveDarkMode = 20, captionColor = 35, textColor = 36, systemDefault = -1;
        int ColorRef(string key)
        {
            if (SystemParameters.HighContrast) return systemDefault;
            var color = ((SolidColorBrush)Resources[key]).Color;
            return color.R | color.G << 8 | color.B << 16;
        }
        void Set(int attribute, int value)
        {
            int result = DwmSetWindowAttribute(source.Handle, attribute, ref value, sizeof(int));
            if (result < 0) System.Diagnostics.Trace.WriteLine($"DWM attribute {attribute}: {result:X8}");
        }
        Set(immersiveDarkMode, !SystemParameters.HighContrast && Answer.DarkTheme ? 1 : 0);
        Set(captionColor, ColorRef("Paper"));
        Set(textColor, ColorRef("Ink"));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    private void ShowNotebook(object sender, RoutedEventArgs e) => OpenNotebook();

    private void OpenNotebook()
    {
        if (notebookWindow == null)
        {
            notebookWindow = new NotebookWindow(Book, Memo) { Owner = this };
            notebookWindow.ApplyTheme(Answer.DarkTheme);
            notebookWindow.Closed += (_, _) => { notebookWindow = null; returnToNotebook = false; };
            notebookWindow.StateChanged += (_, _) =>
            {
                if (notebookWindow?.WindowState != WindowState.Minimized) return;
                returnToNotebook = true;
                WindowState = WindowState.Minimized;
                UpdateStandby();
            };
        }
        returnToNotebook = false;
        notebookWindow.Show();
        notebookWindow.WindowState = WindowState.Normal;
        notebookWindow.Activate();
    }

    private async Task DiscoverLocalAsync()
    {
        using var current = new CancellationTokenSource();
        discovery = current;
        try
        {
            UpdateNearby(await LocalModels.DiscoverAsync(SettingsTransport, current.Token));
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        finally { discovery = null; }
    }

    private void UpdateNearby(LocalModels[] found)
    {
        nearby = found;
        FollowPanel?.RefreshLearning();
        if (settings == null)
        {
            ModelButton.ToolTip = nearby.Length > 0 ? $"已检测到 {nearby.Length} 个本机服务" : "打开模型设置";
            UpdateActions();
            UpdateFollowControls();
        }
    }

    private async Task DiscoverAsync(string address)
    {
        using var current = new CancellationTokenSource();
        discovery = current;
        ModelName.Text = "正在连接 Magpie…";
        try
        {
            var ids = await Tutor.ModelsAsync(ModelSettings.Magpie(address: address), current.Token, 2);
            if (current.IsCancellationRequested) return;
            models = ids;
            settings = ModelSettings.Magpie(Tutor.PreferredModel(ids), address);
            discoveredSelection = true;
            UpdateModel();
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (StudyException ex)
        {
            if (current.IsCancellationRequested) return;
            ModelName.Text = "本地查词";
            ConnectionError.Text = $"Magpie 未连接。{ex.Message}";
            ConnectionError.Visibility = Visibility.Visible;
        }
        finally { discovery = null; }
    }

    internal void UpdateShortcuts()
    {
        if (Bindings == null) return;
        ShowStudyShortcut(Bindings.Study, Bindings.StudyError);
        ShowFollowShortcut(Bindings.Follow, Bindings.FollowError);
        MaskKey.Visibility = Bindings.MaskError == 0 ? Visibility.Visible : Visibility.Collapsed;
        MaskError.Visibility = Bindings.MaskError == 0 ? Visibility.Collapsed : Visibility.Visible;
        MaskHint.Text = Bindings.MaskError == 0 ? Bindings.Mask.ToString() : "";
        UpdateStandby();
    }

    internal void ShowStudyShortcut(VideoChord chord, int error = 0)
    {
        ShortcutLabel.Text = error == 0 ? chord.ToString() : "";
        StudyKey.Visibility = error == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShortcutError.Visibility = error == 0 ? Visibility.Collapsed : Visibility.Visible;
        Placeholder.Text = error == 0 ? $"粘贴英文台词，或在视频窗口按 {ShortcutLabel.Text}"
            : "粘贴英文台词，或点「本地取句」识别字幕";
        UpdateFollowControls();
        UpdateExample();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        if (Preferences is { } page)
        {
            if (!quitting && page.ConfirmDiscard())
            {
                e.Cancel = true;
                return;
            }
            LeaveSettings(false);
        }
        standbyHidden = true;
        if (Preview != null) CloseLesson();
        Standby?.Hide();
        CloseReading();
        notebookWindow?.Close();
        Follow.Learning.Disable();
        Follow.StopMask(forget: true);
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
        if (Tour != null) CloseTour();
        Standby?.Close();
        Application.Current.SessionEnding -= SessionEnding;
        Tray?.Dispose();
        Tray = null;
        shortcut?.Dispose();
        Bindings?.Dispose();
        discovery?.Cancel();
    }

    internal void BindStudyShortcut(VideoChord chord, Func<VideoWindow?> resolve)
    {
        shortcut = new StudyShortcut((HwndSource)PresentationSource.FromVisual(this), chord, () => OnShortcut(resolve), chord.Key);
    }

    internal async void OnShortcut(Func<VideoWindow?> resolve)
    {
        if (Configuring) return;
        var target = resolve();
        if (target == null)
        {
            if (operation == null)
            {
                ShowTargetError("请先切换到视频窗口再试，不能捕获桌面或本应用。");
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
        if (Preview != null && key == Key.Escape)
        {
            CloseLesson();
            return true;
        }
        if (Configuring) return false;
        if (key == Key.Escape)
        {
            if (Lookup.ContextMenu is { IsOpen: true } menu) menu.IsOpen = false;
            else if (Reading?.More.ContextMenu is { IsOpen: true } more) more.IsOpen = false;
            else if ((Reading?.Previous ?? Previous).ContextMenu is { IsOpen: true } previous) previous.IsOpen = false;
            else if (SourceButton.ContextMenu.IsOpen) SourceButton.ContextMenu.IsOpen = false;
            else if (FollowToggle.ContextMenu is { IsOpen: true } picker) picker.IsOpen = false;
            else ReturnToVideo();
            return true;
        }
        if (modifiers == ModifierKeys.None && key is Key.PageUp or Key.PageDown &&
            studySession?.Card != null && (Reading != null || !Result.IsKeyboardFocusWithin))
        {
            var scroll = Reading?.Explanation.DetailScroll ?? Page;
            if (key == Key.PageDown) scroll.PageDown();
            else scroll.PageUp();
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
        UpdateStandby();
        selected?.Activate();
    }

    internal void StartOnboarding()
    {
        try
        {
            var step = store.ResumeStep();
            if (!store.Exists || step != SetupStep.Welcome) ShowTour(step);
        }
        catch (StudyException ex) { ShowError(ex.Message); }
    }

    private void OpenTour(object sender, RoutedEventArgs e) => ShowTour(SetupStep.Welcome);

    private void ShowTour(SetupStep step)
    {
        if (Configuring || operation != null) return;
        ClearPermission();
        discovery?.Cancel();
        var tour = new FirstRun(this, store, settings, step);
        tour.Exit += CloseTour;
        tour.Selected += ApplyConnection;
        Home.Visibility = Visibility.Collapsed;
        TourHost.Content = tour;
        TourHost.Visibility = Visibility.Visible;
    }

    private void CloseTour()
    {
        Tour?.Stop();
        TourHost.Content = null;
        TourHost.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        TourButton.Focus();
    }

    private void Configure(object sender, RoutedEventArgs e)
    {
        if (Configuring) return;
        if (awaitingPermission != null)
        {
            ClearPermission();
            Notice("未发送文字。");
        }
        settingsOrigin = sender as UIElement;
        SettingsBackLabel.Text = LocalMode ? "返回查词" : "返回精读";
        readingOffset = Page.VerticalOffset;
        discovery?.Cancel();
        var page = new SettingsPage(store, settings, models, Timings, SettingsTransport, nearby);
        page.Memo.Bind(Memo);
        page.SaveStills.IsChecked = Follow.SaveStills;
        if (Follow.StillError is { } stillError) SettingsActivity.Text = stillError;
        page.SaveStills.Click += (_, _) =>
        {
            Follow.ChooseStills(page.SaveStills.IsChecked == true);
            if (!Follow.SaveStills) readingStill = null;
            if (Follow.StillError is { } error) SettingsActivity.Text = error;
        };
        page.Discovered += UpdateNearby;
        page.ApplyTheme(Answer.DarkTheme);
        page.Resources[typeof(Button)] = Resources[typeof(Button)];
        page.Saved += () => LeaveSettings(true);
        page.Discarded += () => LeaveSettings(false);
        page.ActivityChanged += text => SettingsActivity.Text = text;
        page.InstallerLaunched += Quit;
        if (updates != null) page.EnableUpdates(updates, sender == Settings);
        Page.Visibility = ReadingFooter.Visibility = ReadingActions.Visibility = Visibility.Collapsed;
        SettingsActions.Visibility = SettingsHost.Visibility = Visibility.Visible;
        SettingsHost.Content = page;
        if (sender == ShortcutError || sender == FollowError || sender == MaskError) page.Shortcuts.IsExpanded = true;
    }

    private void BackFromSettings(object sender, RoutedEventArgs e)
    {
        if (Preferences is { } page && !page.ConfirmDiscard()) LeaveSettings(false);
    }

    private void LeaveSettings(bool saved)
    {
        if (Preferences is not { } page) return;
        page.Dispose();
        SettingsHost.Content = null;
        SettingsActivity.Text = "";
        SettingsActions.Visibility = SettingsHost.Visibility = Visibility.Collapsed;
        Page.Visibility = ReadingFooter.Visibility = ReadingActions.Visibility = Visibility.Visible;
        if (saved)
        {
            ApplyConnection(page.Value, page.Models);
            if (settings is { AllowText: true } && page.FirstLesson is { } lesson && Result.Text.Length == 0)
            {
                SetLine(Tutor.Sample);
                studySession = StudySession.FromValidation(settings, lesson);
                DisplayCard();
                Notice("已启用模型。", showOnHome: false);
            }
            else Notice(settings == null ? "" : !settings.AllowText ? "已保存，仅本地识别。"
                : Follow.Live ? "已保存。在跟看浮窗打开「AI 提取」即可从当前句开始。" : "已启用模型。");
        }
        UpdateLayout();
        if (settingsOrigin?.IsVisible == true) settingsOrigin.Focus();
        else Settings.Focus();
        if (!saved) Page.ScrollToVerticalOffset(readingOffset);
        settingsOrigin = null;
    }

    private void ApplyConnection(ModelSettings? value, string[] ids)
    {
        CancelOperation();
        Follow.Learning.Disable();
        discovery?.Cancel();
        models = ids;
        settings = value;
        discoveredSelection = false;
        if (value == null) UpdateNearby([]);
        ClearContext();
        UpdateModel();
    }

    private void UpdateModel()
    {
        ConnectionError.Visibility = Visibility.Collapsed;
        string? provider = settings == null ? null : ModelPreset.Resolve(settings.Provider, settings.PresetId)?.Name
            ?? (settings.Provider == Provider.Custom ? "兼容服务" : settings.Provider.ToString());
        if (settings != null) ModelName.Text = settings.AllowText ? settings.Model : $"仅本地 · {settings.Model}";
        ModelButton.ToolTip = settings == null ? "打开模型设置" : $"{provider} · {settings.Model}";
        FollowPanel?.RefreshLearning();
        UpdateFollowControls();
        if (operation != null) return;
        ClearAnswer();
    }

    private void OpenLocal(object sender, RoutedEventArgs e)
    {
        SystemReader.IsEnabled = operation == null && !Follow.Live && Follow.MaskTarget == null;
        SystemReader.IsChecked = Follow.UseSystemOcr;
        SourceButton.ContextMenu.PlacementTarget = SourceButton;
        SourceButton.ContextMenu.IsOpen = true;
    }

    private void ChangeReader(object sender, RoutedEventArgs e)
    {
        if (operation != null || Follow.Live || Follow.MaskTarget != null) return;
        Follow.UseSystemOcr = SystemReader.IsChecked;
        Notice(Follow.UseSystemOcr ? "本次运行使用系统 OCR，需英语（美国）识别组件。" : "已切换到内置离线识别。");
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
        if (LocalMode)
        {
            Result.Text = StudyLesson.Line;
            studySession = StudySession.LocalSentence(StudyLesson.Line, example: true);
            DisplayCard();
            SourceLine.Focus();
            return;
        }
        Result.Text = "I am asking you to take a few ounces of lukewarm coffee";
        Result.Focus();
        Result.CaretIndex = Result.Text.Length;
    }

    private void ReplaceExample(object sender, RoutedEventArgs e)
    {
        Result.Clear();
        Result.Focus();
    }

    private async void PreviewLesson(object sender, RoutedEventArgs e)
    {
        if (Configuring || operation != null) return;
        var lesson = new OfflineLesson();
        lesson.Card.DarkTheme = Answer.DarkTheme;
        lesson.Exit += CloseLesson;
        lesson.Connect += () => { CloseLesson(); Configure(ModelButton, new()); };
        LessonHost.Content = lesson;
        Home.Visibility = Visibility.Collapsed;
        LessonHost.Visibility = Visibility.Visible;
        await lesson.PlayAsync(!SystemParameters.ClientAreaAnimation, studySession?.Example == true ? studySession.Selection : null);
    }

    private void CloseLesson()
    {
        Preview?.Stop();
        LessonHost.Content = null;
        LessonHost.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        (studySession?.Example == true ? PreviewExample : PreviewGuide).Focus();
    }

    private void UpdateExample()
    {
        bool example = studySession?.Example == true;
        bool word = studySession?.Selection != null;
        ReplaceLine.Visibility = PreviewExample.Visibility = example ? Visibility.Visible : Visibility.Collapsed;
        ExampleShortcut.Visibility = example && !word && StudyKey.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        if (!example)
        {
            ExampleInfo.Visibility = Visibility.Collapsed;
            return;
        }
        bool saved = Book.Entries.Any(entry => entry.Sentence == StudyLesson.Line);
        ExampleInfo.Visibility = saved || !word ? Visibility.Visible : Visibility.Collapsed;
        ExampleSaved.Visibility = saved ? Visibility.Visible : Visibility.Collapsed;
        ExampleTip.Visibility = !saved && !word ? Visibility.Visible : Visibility.Collapsed;
        ExampleTip.Text = $"点一下 {StudyLesson.Word}，看看它和整段短语的意思。";
        PreviewExample.Content = word ? "✧  看 AI 语境释义" : "✧  看 AI 如何讲解这句";
        ExampleShortcut.Text = $"看视频时，暂停后按 {ShortcutLabel.Text} 即可查当前台词。";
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
        Follow.ChangeSource(target);
        selected = target;
        SourceLabel.Text = target.Title;
        Capture.ToolTip = target.ToString();
        Capture.Visibility = Visibility.Visible;
        Capture.IsEnabled = true;
        UpdateFollowControls();
    }

    private void Select(VideoWindow target)
    {
        ClearAnswer();
        ClearContext();
        SetSource(target);
        Notice("已选择窗口。点「本地取句」中的「识别字幕」即可取句。");
    }

    private void SetLine(string text)
    {
        readingStill = null;
        settingCaption = true;
        try { Result.Text = text; }
        finally { settingCaption = false; }
    }

    private void LineChanged(object sender, TextChangedEventArgs e)
    {
        Placeholder.Visibility = Result.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (settingCaption) return;
        readingStill = null;
        CancelOperation();
        ClearContext();
        ClearAnswer();
        Notice("");
    }

    private void UpdateActions()
    {
        bool idle = operation == null;
        bool hasLine = !string.IsNullOrWhiteSpace(Result.Text);
        bool canRestore = studySession?.CanRestore == true;
        bool hasSentence = studySession?.HasSentence == true;
        Study.IsEnabled = idle && hasLine && !hasSentence;
        bool local = LocalMode;
        if (settings == null) ModelName.Text = local ? "本地查词" : "连接模型";
        ReadLabel.Text = local ? "暂停查词" : "暂停后精读英文字幕";
        PreviewGuide.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
        SourceButton.Visibility = studySession?.Example == true ? Visibility.Collapsed : Visibility.Visible;
        UpdateExample();
        Study.Content = local ? "查看台词" : studySession is { Retry: true, Request.IsSentence: true } ? "重试精读" : "精读整句";
        Study.Visibility = hasSentence || awaitingPermission != null ? Visibility.Collapsed : Visibility.Visible;
        Lookup.IsEnabled = idle && hasLine && WordLookup.Candidates(Result.Text).Any();
        Lookup.Visibility = Lookup.IsEnabled && studySession?.Example != true ? Visibility.Visible : Visibility.Collapsed;
        TryLine.Visibility = hasLine ? Visibility.Collapsed : Visibility.Visible;
        Back.Visibility = canRestore ? Visibility.Visible : Visibility.Collapsed;
        PendingBack.Visibility = !idle && canRestore ? Visibility.Visible : Visibility.Collapsed;
        Retry.Visibility = studySession is { Retry: true } && (hasSentence || !studySession.Request.IsSentence)
            ? Visibility.Visible : Visibility.Collapsed;
        CopyNotes.IsEnabled = idle && notes.Length > 0;
        CopyNotes.Visibility = CopyNotes.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        Guide.Visibility = idle && awaitingPermission == null && studySession?.Card == null ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RetryStudy(object sender, RoutedEventArgs e)
    {
        if (operation == null) await RunAsync(null, true, studySession?.Request);
    }

    private void ChooseWord(object sender, RoutedEventArgs e) => OpenWords();

    private void OpenWords()
    {
        var anchor = Reading?.More ?? Lookup;
        var line = Result.Text.Trim();
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (var word in WordLookup.Menu(line))
        {
            var item = new MenuItem { Header = word.Word };
            item.Click += (_, _) =>
            {
                menu.IsOpen = false;
                if (line == Result.Text.Trim() && Lookup.IsEnabled) LookupWord(word);
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) return;
        Lookup.ContextMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (Lookup.ContextMenu == menu) Lookup.ContextMenu = null;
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

    private void ClearAnswer()
    {
        ClearPermission();
        if (Lookup.ContextMenu is { IsOpen: true } menu) menu.IsOpen = false;
        studySession = null;
        selectedPage = "";
        CopyStatus.Text = "";
        Page.ScrollToTop();
        DisplayCard();
    }

    private async void ReadCaption(object sender, RoutedEventArgs e) => await ReadCaptionAsync();

    internal Task ReadCaptionAsync() => selected == null ? Task.CompletedTask : RunAsync(selected, study: false);

    private void Submit(object sender, RoutedEventArgs e) => SubmitSentence();

    private async void SubmitSentence() => await RunAsync(null, study: true);

    private void Cancel(object sender, RoutedEventArgs e) => CancelOperation();

    private void CancelOperation(bool forLookup = false)
    {
        ClearPermission();
        if (operation == null) return;
        var previous = operation;
        operation = null;
        previous.Cancel();
        Timings.Finish("已取消");
        studySession?.Interrupt(forLookup);
        DisplayCard();
        SetBusy(false);
        Notice("已取消，可以修改原句后重试。");
    }

    private void SetBusy(bool busy)
    {
        SourceButton.IsEnabled = Sample.IsEnabled = !busy;
        Capture.IsEnabled = !busy && selected != null;
        Result.IsReadOnly = busy;
        ContextActions.IsEnabled = !busy;
        Actions.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        UpdateActions();
        UpdateFollowControls();
        Stop.Visibility = Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RefreshReading();
    }

    private async Task RunAsync(VideoWindow? target, bool study, StudyRequest? request = null)
    {
        bool lookup = request?.Word.Length > 0;
        if (lookup && studySession?.CanRestore != true) parentPage = selectedPage;
        CancelOperation(forLookup: lookup);
        using var current = new CancellationTokenSource();
        var token = current.Token;
        var service = settings;
        request ??= new();
        if (study && service?.AllowText == true) Timings.Begin(request, target != null, service.Chat);
        if (target != null && !study)
        {
            ClearContext();
            ClearAnswer();
        }
        operation = current;
        notes = "";
        CopyStatus.Text = "";
        selectedPage = "";
        SetBusy(true);
        string stage = "本地识别英文字幕";
        try
        {
            if (target != null)
            {
                SetLine("");
                Notice($"正在{stage}…");
                var frame = await Follow.ReadOnceAsync(target, token);
                var text = frame.Text;
                token.ThrowIfCancellationRequested();
                target.Validate();
                if (study && Follow.RecordStudy(target, text, frame.Still) is { } sentence) SelectCaption(sentence);
                else
                {
                    SetLine(text);
                    if (Follow.SaveStills && frame.Still?.Disabled.IsCancellationRequested == false) readingStill = frame.Still;
                }
                if (text.Length == 0)
                    throw new StudyException("未找到英文字幕，画面可能受保护。请重试或粘贴台词。");
                Notice("已在本机识别。");
            }
            if (!study) return;
            service ??= PermissionCandidate();
            if (service == null)
            {
                var source = Result.Text.Trim();
                if (source.Length == 0) throw new StudyException("请先输入英文台词。");
                if (studySession?.Local != true || request.IsSentence)
                    studySession = StudySession.LocalSentence(source);
                Notice("");
                if (request.WordIndex is int index && !studySession.LookupLocal(new(request.Word, index)))
                    ShowError($"离线词典未收录「{request.Word}」。");
                return;
            }
            if (!service.AllowText)
            {
                AskPermission(service, request);
                return;
            }

            service.RequireTextPermission();
            stage = request.Action;
            var line = Result.Text.Trim();
            var context = historyContext ?? "";
            if (studySession?.Matches(line, context, service) != true)
                studySession = new StudySession(line, context, service);
            Notice(request.IsSentence ? "正在翻译并分析台词…" : request.Word.Length > 0
                ? $"正在查阅「{request.Word}」…" : $"正在讲解「{request.Topic!.Label}」…");
            bool waiting = false;
            bool reused = await studySession.LoadAsync(request, token, card =>
            {
                if (operation != current || token.IsCancellationRequested) return;
                Timings.Observe(request, card);
                DisplayCard();
                if (card != null) Notice(request.Word.Length > 0 ? "正在补充词条…" : "正在生成讲解…");
            }, progress: progress =>
            {
                if (operation != current || token.IsCancellationRequested) return;
                Timings.Observe(progress);
                if (progress.WaitStatus != null) Notice(progress.WaitStatus);
                else if (waiting) Notice("正在请求…");
                waiting = progress.WaitStatus != null;
            });
            token.ThrowIfCancellationRequested();
            Timings.Finish(reused ? "缓存复用" : "完成", reused);
            if (Entry(pending: false) is { } detail) CompleteBookmark(detail);
            Notice(reused ? "已复用本句讲解" : $"{stage}完成", showOnHome: false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or COMException or Win32Exception
                                   or InvalidOperationException or UnauthorizedAccessException or NotSupportedException
                                   or ArgumentException or TimeoutException or StudyException)
        {
            if (operation != current || token.IsCancellationRequested) return;
            Timings.Finish("失败");
            if (studySession?.Local != true) studySession?.Interrupt();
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
                DisplayCard();
            }
        }
    }

    private void Notice(string message, bool showOnHome = true)
    {
        Feedback.Visibility = showOnHome && message.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        Status.SetResourceReference(ForegroundProperty, "Secondary");
        Status.Text = message;
        RefreshReading();
    }

    private void ShowError(string message)
    {
        Feedback.Visibility = Visibility.Visible;
        Status.SetResourceReference(ForegroundProperty, "Warning");
        Status.Text = message;
        RefreshReading();
    }
}
