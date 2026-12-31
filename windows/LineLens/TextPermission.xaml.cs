using System.Windows;
using System.Windows.Controls;

namespace LineLens;

public partial class TextPermission : UserControl
{
    public TextPermission() => InitializeComponent();

    internal void Present(ModelSettings service, string action)
    {
        Recipient.Text = service.Recipient;
        Scope.Text = action + ModelSettings.Disclosure;
        Visibility = Visibility.Visible;
    }
}
