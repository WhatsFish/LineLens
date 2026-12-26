using System.Reflection;
using System.Windows;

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
        Service.SelectionChanged += (_, _) =>
        {
            var provider = (Provider)Service.SelectedIndex;
            Address.IsReadOnly = provider is not (Provider.Custom or Provider.Magpie);
            Address.Text = ModelSettings.DefaultAddress(provider);
            Protocol.IsEnabled = !Address.IsReadOnly;
            Protocol.SelectedIndex = provider is Provider.OpenAI or Provider.Magpie ? 1 : 0;
            Model.Text = "";
            Secret.Clear();
            ResetModels();
        };
        Service.SelectedIndex = (int)(current?.Provider ?? Provider.Magpie);
        if (current != null)
        {
            Address.Text = current.Address;
            Protocol.SelectedIndex = current.Chat ? 0 : 1;
            Secret.Password = current.Key;
            Model.ItemsSource = Models = models ?? [];
            Model.Text = current.Model;
        }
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

    private void ShowMemo(object sender, RoutedEventArgs e)
    {
        if (Owner is MainWindow main) new MaiMemoWindow(main.Memo) { Owner = this }.ShowDialog();
    }

    private void ResetModels()
    {
        refresh?.Cancel();
        refresh = null;
        Refresh.IsEnabled = true;
        Error.Text = "";
        string typed = Model.Text;
        Model.ItemsSource = Models = [];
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
        Provider = (Provider)Service.SelectedIndex,
        Address = Address.Text.Trim(),
        Chat = Protocol.SelectedIndex == 0,
        Model = Model.Text.Trim(),
        Key = Secret.Password.Trim()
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
