using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Input;
using LineLens;
using static StudyCheck;

internal static class TrayCheck
{
    [StructLayout(LayoutKind.Sequential)]
    private struct IconIdentifier
    {
        public int Size;
        public nint Window;
        public int Id;
        public Guid Guid;
    }

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref IconIdentifier identifier, out System.Windows.Int32Rect bounds);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint hwnd, int message, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string message);

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    public static async Task RunAsync()
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        mock.RevealTranslation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), $"LineLens-{Guid.NewGuid():N}.dat"));
        var main = new MainWindow(store, null, mock.Address) { Title = "LineLens · 托盘测试", ShowActivated = false };
        var video = new SampleWindow { ShowInTaskbar = false };
        main.EnableTray();
        try
        {
            main.Show();
            video.Show();
            await Until(() => main.Tray != null && main.ModelName.Text.Contains(ModelSettings.DefaultModel), "tray loaded");
            var tray = main.Tray!;
            var hwnd = new WindowInteropHelper(main).Handle;
            var id = new IconIdentifier { Size = Marshal.SizeOf<IconIdentifier>(), Window = hwnd, Id = TrayIcon.Id };
            bool IconPresent() => Shell_NotifyIconGetRect(ref id, out _) >= 0;
            await Until(IconPresent, "Shell notification entry");
            var menu = tray.Menu.Items.OfType<MenuItem>().ToArray();
            Require(menu.Length == 2, "Tray menu actions");
            const char f24 = (char)0x87;
            var source = Program.Target(video);
            main.BindStudyShortcut(f24, true, () => source);
            const string edit = "Keep this sentence.";
            main.Result.Text = edit;
            void Hide()
            {
                main.Close();
                Require(!main.IsVisible && !IsWindowVisible(hwnd) && IconPresent(), "Window did not hide safely");
            }
            foreach (var message in new[] { 0x0202, 0x0203 })
            {
                Hide();
                SendMessage(hwnd, TrayIcon.Callback, TrayIcon.Id, message);
                await Until(() => main.IsVisible && IsWindowVisible(hwnd), "restored from icon");
                Require(main.Result.Text == edit && mock.Lines.IsEmpty, "Restore altered or submitted the editor");
            }
            Hide();
            SendMessage(hwnd, RegisterWindowMessage("TaskbarCreated"), 0, 0);
            Require(IconPresent() && !main.IsVisible, "Notification area refresh lost the tray icon");
            tray.Menu.Placement = PlacementMode.AbsolutePoint;
            tray.Menu.HorizontalOffset = SystemParameters.WorkArea.Right - 180;
            tray.Menu.VerticalOffset = SystemParameters.WorkArea.Bottom - 100;
            SendMessage(hwnd, TrayIcon.Callback, TrayIcon.Id, 0x0205);
            await Until(() => tray.Menu.IsOpen && menu.All(item => item.IsVisible), "tray context menu");
            tray.Menu.IsOpen = false;
            menu[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(main.IsVisible && main.Result.Text == edit, "Open command");
            Console.WriteLine("PASS shell icon, hidden HWND, click/double-click/menu restores and editor preservation");

            Hide();
            // Dispatch only to this fixture's registered HWND. No key input is synthesized.
            SendMessage(hwnd, 0x0312, f24, (f24 << 16) | 7);
            await Until(() => Answer(main).Contains("我们决定"), "shortcut study after hiding");
            var card = main.Reading ?? throw new InvalidOperationException("Missing reading card");
            double top = card.Top, left = card.Left, height = card.Height;
            Require(card.Original.IsVisible && !card.Explanation.IsVisible && card.Cancel.IsVisible &&
                !main.IsVisible && card.IsActive, "Partial translation opened the full editor or expanded too soon");
            mock.RevealTranslation.SetResult();
            await Until(() => card.Explanation.IsVisible && card.ActualHeight > height, "first usable translation");
            Require(card.Top == top && card.Left == left && !card.Copy.IsVisible && card.Cancel.IsVisible &&
                Answer(main).Contains("今天就到这里。"), "Streaming expansion lost the anchor or exposed incomplete notes");
            mock.ContinueStream.SetResult();
            await Until(() => card.Copy.IsVisible, "completed reading");
            Require(card.IsActive && mock.Lines.Single() == "We decided to call it a day." &&
                Answer(main).Contains("短语｜call it a day"), "Restored study did not activate");
            var answer = Answer(main);
            var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(card), 0, Key.Escape)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            card.Explanation.RaiseEvent(escape);
            await Until(() => escape.Handled && main.Reading == null &&
                VideoWindow.GetForegroundWindow() == source.Handle, "reading card Esc return");
            menu[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(main.IsVisible && mock.Lines.Count == 1 && Answer(main) == answer, "Tray restore resent or lost the study");
            Hide();
            menu[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(Answer(main) == answer && mock.CatalogRequests == 1, "Duplicate discovery or lost study");
            main.HandleShortcut(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None);
            Require(main.IsVisible && main.WindowState == WindowState.Minimized, "Esc should minimize, not hide");
            menu[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Click(main.FollowToggle);
            await Until(() => main.Follow.History.Current != null, "local follow");
            Hide();
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(!main.Follow.Live && main.FollowPanel == null && mock.Lines.Count == 1, "Hidden capture");
            menu[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            main.Result.Text = "Wait.";
            Click(main.Study);
            await Until(() => mock.Lines.Contains("Wait."), "pending study");
            Hide();
            await mock.Aborted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Require(main.Result.Text == "Wait." && !main.CopyNotes.IsEnabled, "Close did not cancel cleanly");
            Console.WriteLine("PASS registered shortcut -> anchored card, first streamed meaning, full view, hidden follow teardown, cancel");
            main.OnFollowShortcut(source);
            await Until(() => main.Follow.History.Current != null, "follow from tray");
            Require(main.FollowPanel?.IsVisible == true, "Follow must not run invisibly");
            menu[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => !IconPresent() && !Application.Current.Windows.Cast<Window>().Contains(main), "tray quit");
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(!main.Follow.Live && main.FollowPanel == null, "Tray quit left capture running");
            using var released = new StudyShortcut((HwndSource)PresentationSource.FromVisual(video), f24, () => { }, true);
            Console.WriteLine("PASS quit from hidden state, shell icon removed, registration reacquired");
        }
        finally
        {
            if (main.Tray is { } tray && Application.Current.Windows.Cast<Window>().Contains(main))
                tray.Menu.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            video.Close();
        }
    }
}
