using System.Windows;

namespace LineLens;

public partial class SettingsWindow : Window
{
    private readonly SettingsStore store;
    internal ModelSettings? Value { get; private set; }

    internal SettingsWindow(SettingsStore store, ModelSettings? current)
    {
        InitializeComponent();
        this.store = store;
        Address.TextChanged += (_, _) => Secret.Clear();
        Service.SelectionChanged += (_, _) =>
        {
            var provider = (Provider)Service.SelectedIndex;
            Address.IsReadOnly = provider != Provider.Custom;
            Address.Text = ModelSettings.DefaultAddress(provider);
            Protocol.IsEnabled = provider == Provider.Custom;
            Protocol.SelectedIndex = provider == Provider.OpenAI ? 1 : 0;
            Model.Clear();
            Secret.Clear();
        };
        Service.SelectedIndex = (int)(current?.Provider ?? Provider.OpenAI);
        if (current != null)
        {
            Address.Text = current.Address;
            Protocol.SelectedIndex = current.Chat ? 0 : 1;
            Model.Text = current.Model;
            Secret.Password = current.Key;
        }
    }

    private void Save(object sender, RoutedEventArgs e) => Apply(new ModelSettings
    {
        Provider = (Provider)Service.SelectedIndex,
        Address = Address.Text.Trim(),
        Chat = Protocol.SelectedIndex == 0,
        Model = Model.Text.Trim(),
        Key = Secret.Password.Trim()
    });

    private void Forget(object sender, RoutedEventArgs e) => Apply(null);

    private void Apply(ModelSettings? settings)
    {
        try
        {
            store.Save(settings);
            Value = settings;
            DialogResult = true;
        }
        catch (StudyException ex) { Error.Text = ex.Message; }
    }
}
