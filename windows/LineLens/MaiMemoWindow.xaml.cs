using System.ComponentModel;
using System.Diagnostics;
using System.Windows;

namespace LineLens;

public partial class MaiMemoWindow : Window
{
    private readonly MaiMemoSync sync;

    internal MaiMemoWindow(MaiMemoSync sync)
    {
        this.sync = sync;
        InitializeComponent();
        Automatic.IsChecked = sync.PreferAutomatic;
        sync.Changed += Update;
        Closed += (_, _) => { Secret.Clear(); sync.Changed -= Update; };
        Update();
    }

    private void Update()
    {
        Login.Visibility = Connect.Visibility = sync.Connected ? Visibility.Collapsed : Visibility.Visible;
        Commands.Visibility = sync.Connected ? Visibility.Visible : Visibility.Collapsed;
        Replacement.Visibility = sync.Expired ? Visibility.Visible : Visibility.Collapsed;
        Connect.Content = sync.Expired ? "验证并更新令牌" : "验证并连接";
        DisconnectAccount.Visibility = sync.Connected || sync.Expired || sync.ReadFailed ? Visibility.Visible : Visibility.Collapsed;
        Secret.IsEnabled = Check.IsEnabled = Sync.IsEnabled = Connect.IsEnabled = Automatic.IsEnabled = !sync.Busy;
        if (sync.Connected)
        {
            Secret.Clear();
            Automatic.IsChecked = sync.PreferAutomatic;
        }
        Status.Text = sync.Busy ? "正在连接墨墨…" : sync.Message;
    }

    private void OpenTokenPage(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://open.maimemo.com/open/api/v1/tokens/openapi") { UseShellExecute = true }); }
        catch (Win32Exception) { Status.Text = "无法打开浏览器，请前往墨墨开放平台获取个人令牌。"; }
    }

    private async void ConnectAccount(object sender, RoutedEventArgs e) => await sync.ConnectAsync(Secret.Password, Automatic.IsChecked == true);
    private async void CheckPlan(object sender, RoutedEventArgs e) => await sync.SyncAsync(true);
    private async void SyncPlan(object sender, RoutedEventArgs e) => await sync.SyncAsync(false);
    private async void Disconnect(object sender, RoutedEventArgs e)
    {
        await sync.DisconnectAsync();
        Secret.Clear();
        Automatic.IsChecked = sync.PreferAutomatic;
    }
    private async void ChangeAutomatic(object sender, RoutedEventArgs e)
    {
        if (sync.Connected) await sync.SetAutomaticAsync(Automatic.IsChecked == true);
    }
}
