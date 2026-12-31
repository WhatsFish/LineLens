using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace LineLens;

public partial class MainWindow
{
    private void OnMaskShortcut()
    {
        if (Follow.CancelSelection()) return;
        if (Follow.MaskTarget != null) { Follow.StopMask(); return; }
        if (Configuring) return;
        var target = Follow.Live ? Follow.Target : foreground?.Invoke();
        if (target == null) { ShowTargetError("请先选择或切换到视频窗口。"); return; }
        Follow.ToggleMask(target, independent: true);
    }

    private void ToggleMask(object sender, RoutedEventArgs e)
    {
        if (Follow.MaskTarget != null || Follow.Live) { OnMaskShortcut(); return; }
        var menu = new ContextMenu { PlacementTarget = MaskToggle, Placement = PlacementMode.Bottom };
        PopulateWindows(menu.Items, target => ApplyMask(target, false));
        MaskToggle.ContextMenu = menu;
        menu.Closed += (_, _) => MaskToggle.ContextMenu = null;
        menu.IsOpen = true;
    }

    private void MaskOptions(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        AddMaskOptions(menu.Items, sender == Standby?.MaskOptions ? foreground?.Invoke() : null);
        button.ContextMenu = menu;
        menu.Closed += (_, _) => button.ContextMenu = null;
        menu.IsOpen = true;
    }

    private void PopulateMaskMenu(MenuItem menu)
    {
        menu.Header = Follow.MaskLabel;
        menu.InputGestureText = MaskHint.Text;
        menu.Items.Clear();
        AddMaskOptions(menu.Items);
    }

    private void AddMaskOptions(ItemCollection items, VideoWindow? front = null)
    {
        var current = Follow.Live ? Follow.Target : Follow.MaskTarget ?? front;
        foreach (bool manual in new[] { false, true })
        {
            var item = new MenuItem { Header = manual ? Follow.SelectionLabel : "自动识别中文行", IsEnabled = !Configuring,
                IsChecked = Follow.MaskTarget != null && manual == (Follow.ManualBox != null) };
            if (current != null) item.Click += (_, _) => ApplyMask(current, manual);
            else
            {
                item.Items.Add(new MenuItem { Header = "正在查找窗口…", IsEnabled = false });
                item.SubmenuOpened += (_, _) => PopulateWindows(item.Items, target => ApplyMask(target, manual));
            }
            items.Add(item);
        }
        if (Follow.MaskTarget == null) return;
        var stop = new MenuItem { Header = "关闭遮罩" };
        stop.Click += (_, _) => Follow.StopMask();
        items.Add(stop);
    }

    private void ApplyMask(VideoWindow target, bool manual)
    {
        if (Configuring) return;
        Follow.SetMask(target, independent: true, choose: manual);
        if (!manual && Follow.MaskTarget == target) target.Activate();
    }
}
