using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace LineLens;

public partial class SettingsWindow : Window
{
    private readonly SettingsStore store;
    internal ModelSettings? Value { get; private set; }
    internal string[] Models { get; private set; } = [];
    private CancellationTokenSource? refresh;

    internal SettingsWindow(SettingsStore store, ModelSettings? current, string[]? models = null, StudyTimings? timings = null)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 20;
        var assembly = typeof(SettingsWindow).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+', 2);
        var revision = version.Length == 2 ? version[1] : assembly.ManifestModule.ModuleVersionId.ToString("N");
        Build.Text = $"LineLens · Windows {version[0]} · 构建 {revision[..Math.Min(10, revision.Length)]}";
        Entries.Text = timings?.Entries.Count > 0 ? string.Join("\n\n", timings.Entries) : "还没有精读或查词记录。";
        this.store = store;
        Closed += (_, _) => refresh?.Cancel();
        Address.TextChanged += (_, _) =>
        {
            Secret.Clear();
            ResetModels();
        };
        Secret.PasswordChanged += (_, _) => ResetModels();
        foreach (var preset in ModelPreset.All.Where(p => p.Id is not ("deepseek" or "openai")))
            Service.Items.Add(new ComboBoxItem { Content = preset.Name, Tag = preset.Id });
        Service.SelectionChanged += (_, _) =>
        {
            var provider = SelectedProvider;
            var preset = ModelPreset.Resolve(provider, SelectedId);
            Address.IsReadOnly = provider is not (Provider.Custom or Provider.Magpie);
            Address.Text = ModelSettings.DefaultAddress(provider, SelectedId);
            Protocol.IsEnabled = !Address.IsReadOnly;
            Protocol.SelectedIndex = provider == Provider.Magpie || preset?.Protocol == "responses" ? 1 : 0;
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
        }
        ShareText.IsChecked = current?.AllowText == true;
        Address.TextChanged += (_, _) => ShareText.IsChecked = false;
        Service.SelectionChanged += (_, _) => ShareText.IsChecked = false;
        Protocol.SelectionChanged += (_, _) => ShareText.IsChecked = false;
        Secret.PasswordChanged += (_, _) => ShareText.IsChecked = false;
        // ComboBox.Text can change on typing, selection or a catalog refresh.
        var text = DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty, typeof(ComboBox));
        EventHandler resetPermission = (_, _) => ShareText.IsChecked = false;
        text.AddValueChanged(Model, resetPermission);
        Closed += (_, _) => text.RemoveValueChanged(Model, resetPermission);
    }

    private void OpenLink(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Win32Exception) { ShowError($"无法打开浏览器：{e.Uri}"); }
    }

    private void ToggleDiagnostics(object sender, RoutedEventArgs e)
    {
        bool show = Report.Visibility != Visibility.Visible;
        if (show)
        {
            Report.MaxHeight = Math.Max(0, Configuration.ActualHeight - SettingsScroll.ScrollableHeight);
            Report.ScrollToTop();
        }

        Configuration.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        Report.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SectionTitle.Text = show ? "性能诊断" : "模型服务";
        Diagnostics.Content = show ? "返回设置" : "性能诊断";
    }

    private void LoadShortcuts(object sender, RoutedEventArgs e)
    {
        if (Owner is not MainWindow { Bindings: { } keys } main || ShortcutRows.Children.Count > 0) return;
        foreach (bool reading in new[] { true, false })
        {
            var chord = reading ? keys.Study : keys.Follow;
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
                    keys.Change(reading, candidate);
                    main.UpdateShortcuts();
                    Error.Foreground = System.Windows.Media.Brushes.DarkSlateGray;
                    Error.Text = $"已应用 {candidate}";
                }
                catch (StudyException ex)
                {
                    var current = reading ? keys.Study : keys.Follow;
                    modifiers.SelectedItem = VideoChord.Options[current.Modifiers];
                    key.SelectedItem = current.Key;
                    ShowError(ex.Message);
                }
            };
            row.Children.Add(new TextBlock { Text = reading ? "暂停精读" : "切换跟看", Width = 80, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(modifiers);
            row.Children.Add(key);
            row.Children.Add(apply);
            ShortcutRows.Children.Add(row);
        }
    }

    private void ShowMemo(object sender, RoutedEventArgs e)
    {
        if (Owner is MainWindow main) new MaiMemoWindow(main.Memo) { Owner = this }.ShowDialog();
    }

    private string? SelectedId => (Service.SelectedItem as ComboBoxItem)?.Tag as string;
    private Provider SelectedProvider => SelectedId == null ? (Provider)Service.SelectedIndex : Provider.Catalog;

    private void ResetModels()
    {
        refresh?.Cancel();
        refresh = null;
        Refresh.IsEnabled = true;
        Error.Text = "";
        string typed = Model.Text;
        Model.ItemsSource = Models = ModelPreset.Resolve(SelectedProvider, SelectedId)?.Models ?? [];
        Model.Text = typed;
    }

    private async void RefreshModels(object sender, RoutedEventArgs e)
    {
        using var current = new CancellationTokenSource();
        refresh = current;
        Refresh.IsEnabled = false;
        Error.Foreground = System.Windows.Media.Brushes.DarkSlateGray;
        Error.Text = "正在获取模型列表…";
        try
        {
            var ids = await Tutor.ModelsAsync(Draft(), current.Token);
            if (current.IsCancellationRequested) return;
            string typed = Model.Text;
            Model.ItemsSource = Models = ids;
            Model.Text = string.IsNullOrWhiteSpace(typed) ? Tutor.PreferredModel(ids) : typed;
            Error.Text = $"已获取 {ids.Length} 个模型，可在下拉框中选择。";
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (StudyException ex)
        {
            if (!current.IsCancellationRequested) ShowError(ex.Message);
        }
        finally
        {
            if (refresh == current)
            {
                refresh = null;
                Refresh.IsEnabled = true;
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
        AllowText = ShareText.IsChecked == true
    };

    private void Save(object sender, RoutedEventArgs e) => Apply(Draft());

    private void Forget(object sender, RoutedEventArgs e) => Apply(null);

    private void Apply(ModelSettings? settings)
    {
        try
        {
            store.Save(settings);
            Value = settings;
            DialogResult = true;
        }
        catch (StudyException ex) { ShowError(ex.Message); }
    }

    private void ShowError(string message)
    {
        Error.Foreground = System.Windows.Media.Brushes.Firebrick;
        Error.Text = message;
    }
}
