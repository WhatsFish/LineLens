using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LineLens;

internal sealed class MaiMemoWindow : Window
{
    internal MaiMemoSettings Panel { get; } = new();

    internal MaiMemoWindow(MaiMemoSync sync)
    {
        Title = "墨墨背单词";
        Width = 424;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Panel.Margin = new Thickness(22);
        Panel.Divider.Visibility = Visibility.Visible;
        Panel.Bind(sync);
        Content = Panel;
        SetResourceReference(BackgroundProperty, "Paper");
        SourceInitialized += (_, _) => ApplyTheme(Owner is NotebookWindow { Dark: true });
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    internal void ApplyTheme(bool dark) => MaiMemoSettings.ApplyTheme(Resources, dark);
}

public partial class MaiMemoSettings : UserControl
{
    private MaiMemoSync? sync;
    private bool replacing;

    internal static void ApplyTheme(ResourceDictionary resources, bool dark)
    {
        MainWindow.ApplyPalette(resources, dark);
        string theme = dark ? "Dark" : "Light";
        resources.MergedDictionaries.Clear();
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"/PresentationFramework.Fluent;component/Themes/Fluent.{theme}.xaml", UriKind.Relative)
        });
    }

    public MaiMemoSettings()
    {
        InitializeComponent();
        Secret.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (Connect.IsEnabled && !e.IsRepeat) ConnectAccount(Secret, e);
        };
        Loaded += async (_, _) =>
        {
            if (sync == null) return;
            sync.Changed += Refresh;
            await sync.CheckAccessAsync();
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            if (sync != null) sync.Changed -= Refresh;
            Secret.Clear();
            replacing = false;
        };
    }

    internal void Bind(MaiMemoSync value)
    {
        if (IsLoaded && sync != null) sync.Changed -= Refresh;
        sync = value;
        if (IsLoaded) sync.Changed += Refresh;
        Refresh();
    }

    private void Refresh()
    {
        if (sync == null) return;
        bool linked = sync.Connected || sync.Expired || sync.ReadFailed;
        bool editing = replacing || !linked || sync.Expired;
        Login.Visibility = Verification.Visibility = TokenLink.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        More.Visibility = linked ? Visibility.Visible : Visibility.Collapsed;
        More.IsEnabled = Sync.IsEnabled = !sync.Busy;
        Check.Visibility = Replace.Visibility = Rule.Visibility = Commands.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        Check.IsEnabled = !sync.ReadFailed;
        Cancel.Visibility = replacing && !sync.Expired ? Visibility.Visible : Visibility.Collapsed;
        Secret.IsEnabled = Cancel.IsEnabled = !sync.Verifying;
        Automatic.IsEnabled = !sync.Verifying && (!sync.Busy || sync.Automatic);
        if (linked) Automatic.IsChecked = sync.PreferenceKnown ? sync.PreferAutomatic : null;
        Instruction.Text = linked ? "请使用同一账号的新令牌。切换账号请先断开连接。" :
            "请在墨墨 App 开启自动同步。令牌由当前 Windows 用户加密保护。";
        Connect.Content = linked ? "验证并更新" : "验证并连接";
        RefreshSecret();
        Sync.Content = sync.ReadFailed ? "重试读取" : "立即同步";
        LockIcon.Visibility = sync.ReadFailed ? Visibility.Visible : Visibility.Collapsed;
        if (sync.ReadFailed) Pending.Foreground = Brushes.DarkOrange;
        else Pending.SetResourceReference(ForegroundProperty, "Ink");
        int count = sync.PendingCount;
        Pending.Text = sync.ReadFailed ? "同步已暂停" : sync.Busy ? "正在同步…" :
            count > 0 ? $"{count} 个词条待同步" : "暂无待同步词条";
        Status.Text = sync.Verifying ? "正在验证令牌…" : !editing && sync.ReadFailed ?
            !sync.PreferenceKnown || sync.Message != MaiMemoSync.PausedMessage ? sync.Message :
            sync.PreferAutomatic ? "读取 Windows 凭据后将恢复自动同步。" : "读取 Windows 凭据后可手动同步收藏。"
            : sync.Busy ? "" : sync.Message;
        Status.Visibility = Status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SecretChanged(object sender, RoutedEventArgs e) => RefreshSecret();

    private void RefreshSecret()
    {
        Placeholder.Visibility = Secret.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Connect.IsEnabled = sync is { Busy: false } && !string.IsNullOrWhiteSpace(Secret.Password);
    }

    private void ShowMenu(object sender, RoutedEventArgs e)
    {
        More.ContextMenu.PlacementTarget = More;
        More.ContextMenu.IsOpen = true;
    }

    private void UpdateToken(object sender, RoutedEventArgs e)
    {
        replacing = true;
        Refresh();
        Secret.Focus();
    }

    private void CancelUpdate(object sender, RoutedEventArgs e)
    {
        replacing = false;
        Secret.Clear();
        Refresh();
    }

    internal const string TokenUrl = "https://open.maimemo.com/open/api/v1/tokens/openapi";
    private void OpenTokenPage(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(TokenUrl) { UseShellExecute = true }); }
        catch (Win32Exception)
        {
            Status.Text = "无法打开浏览器，请前往墨墨开放平台获取个人令牌。";
            Status.Visibility = Visibility.Visible;
        }
    }

    private async void ConnectAccount(object sender, RoutedEventArgs e)
    {
        if (sync == null || sync.Busy || !Connect.IsEnabled) return;
        if (await sync.ConnectAsync(Secret.Password, Automatic.IsChecked == true)) CancelUpdate(sender, e);
    }

    private async void CheckPlan(object sender, RoutedEventArgs e)
    {
        if (sync != null) await sync.SyncAsync(true);
    }

    private async void SyncPlan(object sender, RoutedEventArgs e)
    {
        if (sync != null) await (sync.ReadFailed ? sync.CheckAccessAsync(interactive: true) : sync.SyncAsync(false));
    }

    private async void Disconnect(object sender, RoutedEventArgs e)
    {
        if (sync == null || MessageBox.Show(Window.GetWindow(this),
            "将移除本机令牌和同步记录。单词本中的收藏和墨墨学习计划都会保留。", "断开墨墨连接？",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        await sync.DisconnectAsync();
        CancelUpdate(sender, e);
        if (!sync.Connected && !sync.Expired && !sync.ReadFailed) Automatic.IsChecked = true;
    }

    private async void ChangeAutomatic(object sender, RoutedEventArgs e)
    {
        if (sync != null && (sync.Connected || sync.ReadFailed || sync.Expired))
            await sync.SetAutomaticAsync(Automatic.IsChecked == true);
    }
}
