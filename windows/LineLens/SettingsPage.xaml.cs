using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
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
    private readonly bool firstConnection;
    private readonly HttpClient? transport;
    private bool validated;
    private CancellationTokenSource? pending;

    internal SettingsPage(SettingsStore store, ModelSettings? current, string[]? models = null, StudyTimings? timings = null,
        HttpClient? transport = null)
    {
        InitializeComponent();
        var assembly = typeof(SettingsPage).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+', 2);
        var revision = version.Length == 2 ? version[1] : assembly.ManifestModule.ModuleVersionId.ToString("N");
        Build.Text = $"LineLens · Windows {version[0]} · 构建 {revision[..Math.Min(10, revision.Length)]}";
        Entries.Text = timings?.Entries.Count > 0 ? string.Join("\n\n", timings.Entries) : "还没有精读或查词记录。";
        this.store = store;
        this.transport = transport;
        firstConnection = current == null || current.NeedsValidation || !store.Exists;
        if (firstConnection) SectionTitle.Text = "连接你的第一个模型";
        Loaded += (_, _) =>
        {
            if (disposed) return;
            if (Shortcuts.IsExpanded) LoadShortcuts(Shortcuts, new RoutedEventArgs());
            else Service.Focus();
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
        };
        if (current?.Provider == Provider.Catalog)
            Service.SelectedItem = Service.Items.OfType<ComboBoxItem>().Single(i => i.Tag as string == current.PresetId);
        else
            Service.SelectedIndex = (int)(current?.Provider ?? Provider.Magpie);
        if (current != null)
        {
            Address.Text = current.Address;
            Protocol.SelectedIndex = current.Chat ? 0 : 1;
            Secret.Password = current.Key;
            Model.ItemsSource = Models = models is { Length: > 0 } ? models : ModelPreset.Resolve(current.Provider, current.PresetId)?.Models ?? [];
            Model.Text = current.Model;
            Streaming.IsChecked = current.Streaming;
            FastStudy.IsChecked = current.FastStudy;
        }
        ShareText.IsChecked = current?.AllowText == true;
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

    internal void ApplyTheme(bool dark)
    {
        var theme = dark ? "Dark" : "Light";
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

    private void LoadShortcuts(object sender, RoutedEventArgs e)
    {
        RevealSection(sender, e);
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
            var label = action switch { VideoAction.Study => "暂停精读", VideoAction.Follow => "切换跟看", _ => "遮中文" };
            row.Children.Add(new TextBlock { Text = label, Width = 80, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(modifiers);
            row.Children.Add(key);
            row.Children.Add(apply);
            ShortcutRows.Children.Add(row);
        }
    }

    private void ShowMemo(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow main) new MaiMemoWindow(main.Memo) { Owner = main }.ShowDialog();
    }

    private string? SelectedId => (Service.SelectedItem as ComboBoxItem)?.Tag as string;
    private Provider SelectedProvider => SelectedId == null ? (Provider)Service.SelectedIndex : Provider.Catalog;

    private void Changed(bool recipient = false)
    {
        edited = true;
        DiscardPrompt.Visibility = Visibility.Collapsed;
        Enable.IsDefault = true;
        pending?.Cancel();
        pending = null;
        validated = false;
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
        Enable.Content = firstConnection && allowed && !validated ? "验证并保存" : "保存模型设置";
        Refresh.IsEnabled = Enable.IsEnabled = pending == null;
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
                validated = false;
                var card = await Tutor.ValidateAsync(draft, current.Token, progress =>
                {
                    if (pending == current && !current.IsCancellationRequested)
                        Error.Text = progress.WaitStatus ?? "正在验证例句…";
                });
                if (current.IsCancellationRequested) return;
                validated = true;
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
        NeedsValidation = firstConnection && ShareText.IsChecked != true,
        FastStudy = FastStudy.IsChecked == true,
        Streaming = Streaming.IsChecked == true,
        Transport = transport
    };

    private void Save(object sender, RoutedEventArgs e)
    {
        if (pending != null) return;
        if (firstConnection && ShareText.IsChecked == true && !validated) CheckConnection(list: false, save: true);
        else Apply(Draft());
    }

    private void Forget(object sender, RoutedEventArgs e) => Apply(null);

    private void Apply(ModelSettings? settings)
    {
        if (disposed) return;
        try
        {
            store.Save(settings);
            Value = settings;
            Saved?.Invoke();
        }
        catch (StudyException ex) { ShowError(ex.Message); }
    }

    private void ShowError(string message)
    {
        Error.SetResourceReference(ForegroundProperty, "Warning");
        Error.Text = message;
    }
}
