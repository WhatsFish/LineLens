using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Navigation;

namespace LineLens;

public partial class SettingsPage : UserControl, IDisposable
{
    internal event Action? Saved;
    internal event Action? Discarded;
    internal event Action? InstallerLaunched;
    internal event Action<string>? ActivityChanged;
    private readonly DependencyPropertyDescriptor modelText;
    private readonly EventHandler resetPermission;
    private bool disposed;
    private string modelActivity = "";
    private readonly SettingsStore store;
    internal ModelSettings? Value { get; private set; }
    internal string[] Models { get; private set; } = [];
    private bool guided;
    private bool FirstConnection => guided || editing == null || editing.NeedsValidation || !editing.AllowText ||
        editing.Provider != SelectedProvider || editing.PresetId != SelectedId || editing.Address != Address.Text.Trim();
    private readonly HttpClient? transport;
    private StudyCard? SampleCard { get; set; }
    internal StudyCard? FirstLesson => FirstConnection ? SampleCard : null;
    private CancellationTokenSource? pending;

    internal SettingsPage(SettingsStore store, ModelSettings? current, string[]? models = null, StudyTimings? timings = null,
        HttpClient? transport = null, LocalModels[]? nearby = null)
    {
        InitializeComponent();
        var assembly = typeof(SettingsPage).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+', 2);
        var revision = version.Length == 2 ? version[1] : assembly.ManifestModule.ModuleVersionId.ToString("N");
        Build.Text = $"LineLens · Windows {version[0]} · 构建 {revision[..Math.Min(10, revision.Length)]}";
        Entries.Text = timings?.Entries.Count > 0 ? string.Join("\n\n", timings.Entries) : "还没有精读或查词记录。";
        this.store = store;
        ShowTray.IsChecked = store.TrayVisible;
        this.transport = transport;
        if (!store.Exists && current is { Model.Length: > 0 }) temporary = current;
        local = nearby ?? [];
        refreshTimer.Tick += Recheck;
        Advanced.Expanded += (_, _) => KeyPanel.Visibility = Visibility.Visible;
        Advanced.Collapsed += (_, _) => UpdateKeyPanel();
        try { connections = store.Read(); }
        catch (StudyException ex)
        {
            connections = new([], null);
            ShowError(ex.Message + " 保存新配置将替换无法读取的连接。");
            unreadable = true;
        }
        Loaded += (_, _) =>
        {
            if (disposed) return;
            if (guided) return;
            CheckVideo(this, new());
            bool showShortcuts = Shortcuts.IsExpanded;
            Shortcuts.IsExpanded = true;
            LoadShortcuts();
            if (showShortcuts) RevealSection(Shortcuts, new());
            else if (ConnectionList.IsVisible) Detect.Focus();
            else Service.Focus();
            RefreshConnections(this, new());
        };
        Unloaded += (_, _) =>
        {
            refreshTimer.Stop();
            detection?.Cancel();
        };
        Address.TextChanged += (_, _) =>
        {
            Secret.Clear();
            ResetModels();
        };
        Secret.PasswordChanged += (_, _) => ResetModels();
        foreach (var preset in ModelPreset.All.Where(p => p.Id is not ("deepseek" or "openai")))
            Service.Items.Add(new ComboBoxItem { Content = preset.Name + " · Beta", Tag = preset.Id });
        Service.SelectionChanged += (_, _) =>
        {
            var provider = SelectedProvider;
            var preset = ModelPreset.Resolve(provider, SelectedId);
            Address.IsReadOnly = provider is not (Provider.Custom or Provider.Magpie);
            Address.Text = ModelSettings.DefaultAddress(provider, SelectedId);
            Protocol.IsEnabled = !Address.IsReadOnly;
            Protocol.SelectedIndex = provider == Provider.Magpie || preset?.Protocol == "responses" ? 1 : 0;
            Streaming.IsChecked = FastStudy.IsChecked = true;
            Model.Text = preset?.Models.FirstOrDefault() ?? "";
            Secret.Clear();
            ResetModels();
            ShowProvider();
        };
        BeginEdit(current, models);
        if (!unreadable && (connections.Profiles.Length > 0 || current == null || temporary != null)) ShowConnections();
        Address.TextChanged += (_, _) => Changed(recipient: true);
        Service.SelectionChanged += (_, _) => Changed(recipient: true);
        Protocol.SelectionChanged += (_, _) => Changed(recipient: true);
        Secret.PasswordChanged += (_, _) => Changed(recipient: true);
        foreach (var option in new[] { Streaming, FastStudy, ShareText })
        {
            option.Checked += (_, _) => Changed();
            option.Unchecked += (_, _) => Changed();
        }
        // ComboBox.Text can change on typing, selection or a catalog refresh.
        modelText = DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty, typeof(ComboBox));
        resetPermission = (_, _) => Changed(recipient: true);
        modelText.AddValueChanged(Model, resetPermission);
        UpdateOptions();
    }

    internal void BeginSetup(string id)
    {
        if (unreadable) throw new StudyException("无法读取已有模型设置，请在设置中检查连接。");
        guided = true;
        var provider = id switch
        {
            "custom" => Provider.Custom, "magpie" => Provider.Magpie,
            "deepseek" => Provider.DeepSeek, "openai" => Provider.OpenAI, _ => Provider.Catalog
        };
        string? catalog = provider == Provider.Catalog ? id : null;
        var preset = ModelPreset.Resolve(provider, catalog);
        string address = ModelSettings.DefaultAddress(provider, catalog);
        var detected = local.FirstOrDefault(p => p.Profile.ServiceId == id);
        var saved = connections.Profiles.FirstOrDefault(p => p.ServiceId == id && p.Address == address);
        BeginEdit(saved ?? detected?.Profile ?? new ModelSettings
        {
            Provider = provider, PresetId = catalog, Model = preset?.Models.FirstOrDefault() ?? "",
            Key = "", Chat = provider != Provider.Magpie && preset?.Protocol != "responses", Address = address
        }, detected?.Ids);
        Toolbar.Visibility = Preferences.Visibility = About.Visibility = Service.Visibility = ProviderLabel.Visibility =
            Remove.Visibility = Test.Visibility = Visibility.Collapsed;
        SettingsScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Layout.Margin = new Thickness(0);
        ProviderTitle.Visibility = Visibility.Visible;
        ProviderTitle.Text = preset?.Name ?? (provider == Provider.Magpie ? "Magpie" : "自定义接口");
        ProviderHint.Text = preset?.Hint ?? "";
        ShareText.ToolTip = ModelSettings.Disclosure;
        Enable.HorizontalAlignment = HorizontalAlignment.Stretch;
        Enable.Height = 40;
        SampleNote.Text = "验证会发送固定例句，可能消耗服务商额度。精读时会发送台词和相关上下文，截图留在本机。";
        Editor.Children.Remove(SampleNote);
        Editor.Children.Add(SampleNote);
        Advanced.IsExpanded = false;
        Advanced.Margin = new Thickness(0, 14, 0, 10);
        ModelHelp.Visibility = Visibility.Collapsed;
        if (provider == Provider.Custom)
        {
            AdvancedFields.Children.Remove(AddressField);
            AdvancedFields.Children.Remove(ProtocolField);
            Editor.Children.Insert(2, AddressField);
            Editor.Children.Insert(3, ProtocolField);
        }
        else if (provider != Provider.Magpie)
            AddressField.Visibility = ProtocolField.Visibility = Visibility.Collapsed;
        if (preset is { Local: false })
        {
            Editor.Children.Remove(ModelField);
            AdvancedFields.Children.Insert(0, ModelField);
        }
        else
        {
            Editor.Children.Remove(ModelField);
            Editor.Children.Insert(Editor.Children.IndexOf(Advanced), ModelField);
            if (provider != Provider.Custom)
            {
                Editor.Children.Remove(KeyPanel);
                AdvancedFields.Children.Add(KeyPanel);
                if (detected != null)
                {
                    ModelLabel.Text = "模型";
                    Refresh.Visibility = Visibility.Collapsed;
                    Advanced.Expanded += (_, _) => Refresh.Visibility = Visibility.Visible;
                    Advanced.Collapsed += (_, _) => Refresh.Visibility = Visibility.Collapsed;
                }
                else ProviderHint.Text = "请启动本机服务并加载文本模型，然后获取列表。";
            }
        }
        Editor.Children.Remove(FastPanel);
        AdvancedFields.Children.Add(FastPanel);
        UpdateOptions();
    }

    private async void CheckVideo(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow main || !RecheckVideo.IsEnabled) return;
        RecheckVideo.IsEnabled = false;
        string? issue = await main.VideoCheck(main.Follow.UseSystemOcr);
        if (disposed) return;
        VideoIssue.Text = issue == null ? "" : $"{issue}可先在主页粘贴英文台词。";
        VideoWarning.Visibility = issue == null ? Visibility.Collapsed : Visibility.Visible;
        RecheckVideo.IsEnabled = true;
    }

    private void ToggleTray(object sender, RoutedEventArgs e)
    {
        try
        {
            store.SetTrayVisible(ShowTray.IsChecked == true);
            (Window.GetWindow(this) as MainWindow)?.UpdateTrayPreference();
            TrayError.Text = "";
        }
        catch (StudyException ex) { ShowTray.IsChecked = store.TrayVisible; TrayError.Text = ex.Message; }
    }

    internal void ApplyTheme(bool dark)
    {
        var theme = dark ? "Dark" : "Light";
        Resources["ConnectionSurface"] = new SolidColorBrush(dark ? Color.FromRgb(49, 55, 65) : Color.FromRgb(245, 245, 245));
        Resources["ConnectionSelected"] = new SolidColorBrush(dark ? Color.FromRgb(49, 76, 86) : Color.FromRgb(224, 240, 241));
        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"/PresentationFramework.Fluent;component/Themes/Fluent.{theme}.xaml", UriKind.Relative)
        });
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        modelText.RemoveValueChanged(Model, resetPermission);
        if (updates != null) updates.Changed -= ShowRelease;
        pending?.Cancel();
        detection?.Cancel();
        refreshTimer.Stop();
        download?.Cancel();
    }

    internal bool ConfirmDiscard()
    {
        if (!edited) return false;
        if (pending != null)
        {
            pending.Cancel();
            pending = null;
            Error.Text = "";
            UpdateOptions();
        }
        Enable.IsDefault = false;
        DiscardPrompt.Visibility = Visibility.Visible;
        KeepEditing.Focus();
        return true;
    }

    private void DiscardChanges(object sender, RoutedEventArgs e) => Discarded?.Invoke();

    private void ContinueEditing(object sender, RoutedEventArgs e)
    {
        DiscardPrompt.Visibility = Visibility.Collapsed;
        Enable.IsDefault = true;
        Enable.Focus();
    }

    private void UpdateActivity()
    {
        if (!disposed)
            ActivityChanged?.Invoke(download != null ? "下载并校验中…" : pending != null ? modelActivity :
                !CheckUpdate.IsEnabled ? "检查更新中…" : edited ? "未保存" : "");
    }

    private void OpenLink(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Win32Exception) { ShowError($"无法打开浏览器：{e.Uri}"); }
    }

    private void ToggleDisclosure(object sender, RoutedEventArgs e)
    {
        bool show = Details.Visibility != Visibility.Visible;
        Details.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        DisclosureLabel.Text = show ? "收起详情" : "发送详情与撤回";
        if (show) Dispatcher.InvokeAsync(() => Details.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void RevealSection(object sender, RoutedEventArgs e)
    {
        var section = (Expander)sender;
        Dispatcher.InvokeAsync(() =>
        {
            if (section.IsVisible && section.IsExpanded)
                section.BringIntoView(new Rect(0, 0, section.ActualWidth, Math.Min(section.ActualHeight, SettingsScroll.ViewportHeight)));
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void LoadShortcuts()
    {
        if (Window.GetWindow(this) is not MainWindow { Bindings: { } keys } main || ShortcutRows.Children.Count > 0) return;
        foreach (var action in Enum.GetValues<VideoAction>())
        {
            var chord = keys.Chord(action);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var choices = VideoChord.Options.Where(pair => pair.Key is 1 or 2 || pair.Key == chord.Modifiers)
                .Select(pair => pair.Value).ToArray();
            var modifiers = new ComboBox { ItemsSource = choices, SelectedItem = VideoChord.Options[chord.Modifiers],
                Width = choices.Length == 2 ? 80 : 144, Margin = new Thickness(0) };
            var key = new ComboBox { ItemsSource = "1234567890ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray(), SelectedItem = chord.Key,
                Width = 64, Margin = new Thickness(8, 0, 8, 0) };
            var apply = new Button { Content = "应用", Padding = new Thickness(9, 4, 9, 4) };
            apply.Click += (_, _) =>
            {
                try
                {
                    var candidate = new VideoChord(VideoChord.Options.Single(pair => Equals(pair.Value, modifiers.SelectedItem)).Key,
                        (char)key.SelectedItem);
                    keys.Change(action, candidate);
                    main.UpdateShortcuts();
                    ShortcutStatus.SetResourceReference(ForegroundProperty, "Accent");
                    ShortcutStatus.Text = $"已应用 {candidate}";
                }
                catch (StudyException ex)
                {
                    var current = keys.Chord(action);
                    modifiers.SelectedItem = VideoChord.Options[current.Modifiers];
                    key.SelectedItem = current.Key;
                    ShortcutStatus.SetResourceReference(ForegroundProperty, "Warning");
                    ShortcutStatus.Text = ex.Message;
                }
            };
            var label = action switch
            {
                VideoAction.Study => connections.LocalOnly ? "暂停查词" : "暂停精读",
                VideoAction.Follow => "切换跟看",
                _ => "遮中文"
            };
            row.Children.Add(new TextBlock { Text = label, Width = 80, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(modifiers);
            row.Children.Add(key);
            row.Children.Add(apply);
            ShortcutRows.Children.Add(row);
        }
    }


    private string? SelectedId => (Service.SelectedItem as ComboBoxItem)?.Tag as string;
    private Provider SelectedProvider => SelectedId == null ? (Provider)Service.SelectedIndex : Provider.Catalog;

    private void Changed(bool recipient = false)
    {
        if (loading) return;
        edited = true;
        DiscardPrompt.Visibility = Visibility.Collapsed;
        Enable.IsDefault = true;
        pending?.Cancel();
        pending = null;
        SampleCard = null;
        if (recipient) ShareText.IsChecked = false;
        Error.Text = "";
        UpdateOptions();
    }

    private void UpdateOptions()
    {
        bool allowed = ShareText.IsChecked == true;
        Streaming.Visibility = Address.IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
        FastStudy.Visibility = ModelSettings.SupportsFastStudy(SelectedProvider, SelectedId, Model.Text.Trim(), Protocol.SelectedIndex == 0)
            ? Visibility.Visible : Visibility.Collapsed;
        Enable.Content = FirstConnection && allowed && SampleCard == null ? "验证并保存" :
            editing != connections.Active ? "保存并使用" : "保存模型设置";
        Refresh.IsEnabled = Enable.IsEnabled = pending == null;
        if (guided)
        {
            ShareText.Content = ModelPreset.Resolve(SelectedProvider, SelectedId) is { Local: false }
                ? new TextBlock { Text = $"允许向 {ProviderTitle.Text} 的 {Model.Text} 发送文字", TextWrapping = TextWrapping.Wrap }
                : "允许向上方服务和所选模型发送文字";
            Enable.Content = "验证并连接";
            Enable.IsEnabled = pending == null && allowed && !string.IsNullOrWhiteSpace(Model.Text) &&
                !string.IsNullOrWhiteSpace(Address.Text) &&
                (ModelPreset.Resolve(SelectedProvider, SelectedId) is not { Local: false } || !string.IsNullOrWhiteSpace(Secret.Password));
        }
        Test.IsEnabled = allowed && pending == null;
        UpdateActivity();
    }

    private void ResetModels()
    {
        string typed = Model.Text;
        Model.ItemsSource = Models = ModelPreset.Resolve(SelectedProvider, SelectedId)?.Models ?? [];
        Model.Text = typed;
    }

    private void RefreshModels(object sender, RoutedEventArgs e) => CheckConnection(list: true);

    private void TestConnection(object sender, RoutedEventArgs e) => CheckConnection(list: false);

    private async void CheckConnection(bool list, bool save = false)
    {
        if (disposed || pending != null) return;
        var draft = Draft();
        if (save)
        {
            try { Updated(draft); }
            catch (StudyException ex) { ShowError(ex.Message); return; }
        }
        using var current = new CancellationTokenSource();
        pending = current;
        modelActivity = list ? "获取模型中…" : "验证精读中…";
        UpdateOptions();
        Error.SetResourceReference(ForegroundProperty, "Accent");
        Error.Text = list ? "正在获取模型列表…" : "正在验证例句…";
        try
        {
            if (!list)
            {
                SampleCard = null;
                var card = await Tutor.ValidateAsync(draft, current.Token, progress =>
                {
                    if (pending == current && !current.IsCancellationRequested)
                        Error.Text = progress.WaitStatus ?? (guided ? Error.Text : "正在验证例句…");
                }, onboarding: guided, preview: guided ? partial =>
                {
                    if (pending == current && !current.IsCancellationRequested)
                        Error.Text = "正在验证例句…\n" + partial.Split('\n', 2)[0];
                } : null);
                if (current.IsCancellationRequested) return;
                SampleCard = card;
                Error.Text = "精读通过 · " + card.Translation;
                if (save) Apply(draft);
                return;
            }
            var ids = await Tutor.ModelsAsync(draft, current.Token);
            if (current.IsCancellationRequested) return;
            string typed = Model.Text;
            var preset = ModelPreset.Resolve(draft.Provider, draft.PresetId);
            string? preferred = preset?.Models.FirstOrDefault(ids.Contains);
            if (draft.Provider == Provider.Magpie) preferred = Tutor.PreferredModel(ids);
            Model.ItemsSource = Models = ids;
            Model.Text = string.IsNullOrWhiteSpace(typed) ? preferred ?? ids[0] : typed;
            Error.Text = $"已获取 {ids.Length} 个模型，可在下拉框中选择。";
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (OperationCanceledException) { ShowError("连接超时，请重试。"); }
        catch (StudyException ex)
        {
            if (!current.IsCancellationRequested)
                ShowError(ex.Message + (list && !ex.Message.Contains("手填") ? " 也可手填模型 ID。" : ""));
        }
        finally
        {
            if (pending == current)
            {
                pending = null;
                if (!disposed) UpdateOptions();
            }
        }
    }

    private ModelSettings Draft() => new()
    {
        Provider = SelectedProvider,
        PresetId = SelectedId,
        Address = Address.Text.Trim(),
        Chat = Protocol.SelectedIndex == 0,
        Model = Model.Text.Trim(),
        Key = Secret.Password.Trim(),
        AllowText = ShareText.IsChecked == true,
        NeedsValidation = FirstConnection && ShareText.IsChecked != true,
        FastStudy = FastStudy.IsChecked == true,
        Streaming = Streaming.IsChecked == true,
        Transport = transport
    };

    private void Save(object sender, RoutedEventArgs e)
    {
        if (disposed || pending != null || guided && !Enable.IsEnabled) return;
        if (unreadable && MessageBox.Show(Window.GetWindow(this), "无法读取原有连接。确认用新配置替换所有连接和密钥？",
            "替换模型设置", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        if (FirstConnection && ShareText.IsChecked == true && SampleCard == null) CheckConnection(list: false, save: true);
        else Apply(Draft());
    }

    private void Forget(object sender, RoutedEventArgs e)
    {
        if (editing == null) return;
        if (MessageBox.Show(Window.GetWindow(this), $"移除 {editing.Model} 的连接、密钥和文字授权？", "移除连接",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            Apply(null);
    }

    private Connections Updated(ModelSettings? settings) =>
        connections.Replace(settings == null || settings.ServiceId == editing?.ServiceId ? editing : null, settings);

    private void Apply(ModelSettings? settings)
    {
        if (disposed) return;
        try
        {
            var updated = Updated(settings);
            if (settings == null)
            {
                Models = [];
                SampleCard = null;
            }
            Commit(updated);
        }
        catch (StudyException ex) { ShowError(ex.Message); }
    }

    private void ShowError(string message)
    {
        Error.SetResourceReference(ForegroundProperty, "Warning");
        Error.Text = message;
    }
}
