using System.IO;
using System.Windows;

namespace LineLens;

public partial class SettingsPage
{
    private bool edited;
    private AppUpdates? updates;
    private CancellationTokenSource? download;

    internal void EnableUpdates(AppUpdates service, bool fromSettings)
    {
        updates = service;
        CheckUpdate.Visibility = Visibility.Visible;
        UpdatePanel.Visibility = Visibility.Visible;
        if (service.Store)
        {
            Automatic.Visibility = Visibility.Collapsed;
            CheckUpdate.Content = "打开商店";
            UpdateStatus.Text = "由 Microsoft Store 管理更新。";
            return;
        }
        Automatic.IsChecked = service.Automatic;
        service.Changed += ShowRelease;
        if (service.Available != null)
        {
            ShowRelease();
            if (fromSettings) Loaded += (_, _) =>
            {
                if (disposed) return;
                CheckUpdate.Focus();
                UpdatePanel.BringIntoView();
            };
        }
    }

    private void ChangeAutomatic(object sender, RoutedEventArgs e)
    {
        if (updates == null) return;
        try { updates.SetAutomatic(Automatic.IsChecked == true); }
        catch (Exception ex) when (AppUpdates.IsFailure(ex))
        {
            Automatic.IsChecked = updates.Automatic;
            UpdateStatus.Text = "无法保存自动检查偏好，请检查本地目录权限。";
        }
    }

    private async void CheckForUpdate(object sender, RoutedEventArgs e)
    {
        if (updates == null) return;
        CheckUpdate.IsEnabled = false;
        UpdateActivity();
        Offer.Visibility = Visibility.Collapsed;
        try
        {
            if (updates.Store) { updates.OpenStore(); return; }
            UpdateStatus.Text = "正在检查更新…";
            await updates.CheckAsync();
            if (!disposed) ShowRelease();
        }
        catch (Exception ex) when (AppUpdates.IsFailure(ex))
        {
            UpdateStatus.Text = updates.Store ? "请在 Microsoft Store 中检查更新。" : "未能确认最新版本，请稍后重试。";
        }
        finally
        {
            CheckUpdate.IsEnabled = true;
            UpdateActivity();
            if (!disposed) UpdatePanel.BringIntoView();
        }
    }

    private void ShowRelease()
    {
        if (updates?.Available is not { } release)
        {
            UpdateStatus.Text = "已是最新版本。";
            Offer.Visibility = Visibility.Collapsed;
            return;
        }
        UpdateStatus.Text = $"发现新版本 · LineLens {release.Version}";
        ReleaseNotes.Text = release.Notes.Length == 0 ? "暂无更新说明。" : release.Notes;
        ReleasePage.NavigateUri = new Uri(release.Page);
        Offer.Visibility = Visibility.Visible;
        bool ready = release.Setup != null && release.Checksum != null;
        Install.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        InstallHint.Text = !ready ? "暂无可校验的 Windows 安装程序。可在发布页查看 ZIP，解压到新目录后再切换。"
            : (release.Setup!.Name.Contains("-unsigned-") ? "此预览版安装程序未签名。" : "") +
              "校验通过后将启动安装向导并退出 LineLens，保留已保存的设置和单词本。ZIP 版不会被覆盖，请改用新安装的快捷方式。";
    }

    private async void InstallUpdate(object sender, RoutedEventArgs e)
    {
        if (download != null) { download.Cancel(); return; }
        if (Window.GetWindow(this) is not MainWindow main || updates?.Available is not { } release) return;
        if (edited || pending != null)
        {
            UpdateStatus.Text = "请先保存设置或重新打开设置，再升级。";
            return;
        }
        using var operation = new CancellationTokenSource();
        download = operation;
        UpdateActivity();
        CheckUpdate.IsEnabled = Preferences.IsEnabled = Configuration.IsEnabled = Diagnostics.IsEnabled = false;
        Install.Content = "取消下载";
        UpdateStatus.Text = "正在下载并校验安装程序…";
        try
        {
            await updates.InstallAsync(release, main.EnsureIdleForUpdate, operation.Token);
            InstallerLaunched?.Invoke();
        }
        catch (Exception ex) when (AppUpdates.IsFailure(ex))
        {
            UpdateStatus.Text = ex is InvalidDataException ? ex.Message :
                operation.IsCancellationRequested ? "已取消更新。" : "未能下载、校验或启动安装程序，LineLens 未退出。";
        }
        finally
        {
            download = null;
            Install.Content = "下载并退出升级";
            CheckUpdate.IsEnabled = Preferences.IsEnabled = Configuration.IsEnabled = Diagnostics.IsEnabled = true;
            UpdateActivity();
        }
    }
}
