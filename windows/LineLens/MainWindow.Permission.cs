using System.Windows;
using System.Windows.Threading;

namespace LineLens;

public partial class MainWindow
{
    private sealed record PendingPermission(ModelSettings Service, StudyRequest Request, string Line, string? Context,
        bool Unsaved);

    private PendingPermission? awaitingPermission;
    private bool discoveredSelection;

    private ModelSettings? PermissionCandidate() =>
        settings ?? (!store.Exists && nearby is [var only] ? only.Profile : null);

    private void AskPermission(ModelSettings service, StudyRequest request)
    {
        var pending = new PendingPermission(service, request, Result.Text, historyContext, discoveredSelection || settings == null);
        awaitingPermission = pending;
        var action = request.Word.Length > 0 ? $"本次查词：{request.Word}。" : "";
        Permission.Present(service, action);
        Reading?.Permission.Present(service, action);
        Notice("允许发送文字后即可继续。", showOnHome: false);
        Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(awaitingPermission, pending) || Configuring) return;
            var prompt = Reading?.Permission ?? Permission;
            prompt.BringIntoView();
            prompt.Decline.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void ClearPermission()
    {
        if (awaitingPermission == null) return;
        awaitingPermission = null;
        Permission.Visibility = Visibility.Collapsed;
        if (Reading != null) Reading.Permission.Visibility = Visibility.Collapsed;
        UpdateActions();
        RefreshReading();
    }

    private void BindPermission(TextPermission prompt)
    {
        prompt.Decline.Click += (_, _) =>
        {
            if (prompt != (Reading?.Permission ?? Permission) || awaitingPermission == null) return;
            ClearPermission();
            Notice("未发送文字。");
            if (Reading != null) Reading.Dismiss.Focus();
            else Result.Focus();
        };
        prompt.Allow.Click += async (_, _) =>
        {
            if (!prompt.IsVisible || prompt != (Reading?.Permission ?? Permission) || Configuring || operation != null ||
                awaitingPermission is not { } pending || pending.Line != Result.Text || pending.Context != historyContext)
                return;
            try
            {
                GrantPermission(pending.Service, pending.Unsaved);
                await RunAsync(null, true, pending.Request);
            }
            catch (StudyException ex) { ShowError(ex.Message); }
        };
    }

    private void GrantPermission(ModelSettings service, bool unsaved)
    {
        if (Configuring || PermissionCandidate() != service)
            throw new StudyException("连接已更改，请重新选择模型。");
        settings = store.SetPermission(service, true, unsaved);
        discoveredSelection = false;
        discovery?.Cancel();
        ClearPermission();
        UpdateModel();
    }
}
