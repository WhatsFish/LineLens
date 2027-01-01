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

    public static async Task RunAsync(bool registerShortcut = true)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        mock.RevealTranslation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), $"LineLens-{Guid.NewGuid():N}.dat"));
        var video = new SampleWindow { ShowInTaskbar = false, ShowActivated = true };
        var main = new MainWindow(store, null, mock.Address, availableWindows: () => [Program.Target(video)])
            { Title = "LineLens · 托盘测试", ShowActivated = false };
        main.EnableTray();
        try
        {
            main.Show();
            video.Show();
            await Until(() => main.Tray != null && main.ModelName.Text.Contains(ModelSettings.DefaultModel), "tray loaded");
            await SetPermission(main, true);
            var tray = main.Tray!;
            var hwnd = new WindowInteropHelper(main).Handle;
            var id = new IconIdentifier { Size = Marshal.SizeOf<IconIdentifier>(), Window = hwnd, Id = TrayIcon.Id };
            bool IconPresent() => Shell_NotifyIconGetRect(ref id, out _) >= 0;
            await Until(IconPresent, "Shell notification entry");
            var menu = tray.Menu.Items.OfType<MenuItem>().ToArray();
            Require(menu.Length == 4 && Equals(menu[1].Header, "入门体验…"), "Tray menu actions");
            const char f24 = (char)0x87;
            var source = Program.Target(video);
            if (registerShortcut) main.BindStudyShortcut(new VideoChord(7, f24), () => source);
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

            video.Activate();
            bool ownsForeground = VideoWindow.GetForegroundWindow() == source.Handle;
            Hide();
            // Dispatch only to this fixture's registered HWND. No key input is synthesized.
            if (registerShortcut) SendMessage(hwnd, 0x0312, f24, (f24 << 16) | 7);
            else main.OnShortcut(() => source);
            await Until(() => mock.Lines.Count == 1, "shortcut study after hiding");
            var card = main.Reading ?? throw new InvalidOperationException("Missing reading card");
            await Task.Delay(300);
            double top = card.Top, left = card.Left, height = card.Height;
            Require(card.Original.IsVisible && !card.Explanation.IsVisible && Answer(main).Length == 0 && card.Cancel.IsVisible &&
                !main.IsVisible && card.IsActive, "Partial translation opened the full editor or expanded too soon");
            var heights = new List<double>();
            card.SizeChanged += (_, e) => heights.Add(e.NewSize.Height);
            mock.RevealTranslation.SetResult();
            await Until(() => card.Explanation.IsVisible, "first usable translation");
            await Task.Delay(450);
            Require(card.ActualHeight > height && heights.Distinct().Count() == 1,
                $"Unstable first translation: {height} -> {string.Join(", ", heights)}");
            Require(card.Top == top && card.Left == left && !card.Copy.IsVisible && card.Cancel.IsVisible &&
                Answer(main).Contains("今天就到这里。"), "Streaming expansion lost the anchor or exposed incomplete notes");
            mock.ContinueStream.SetResult();
            await Until(() => card.Copy.IsVisible, "completed reading");
            await card.Dispatcher.InvokeAsync(card.UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            double finished = card.ActualHeight;
            heights.Clear();
            await Task.Delay(280);
            Require(heights.Count == 0, "Final answer restarted the same expansion");
            card.ShowAnswer(false);
            await Task.Delay(80);
            card.ShowAnswer(true);
            await Task.Delay(300);
            Require(Math.Abs(card.ActualHeight - finished) < 1, "Interrupted resize landed at a stale destination");
            card.AllowMotion = false;
            card.ShowAnswer(false);
            await card.Dispatcher.InvokeAsync(card.UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(card.Height == 216, "Reduced motion still interpolated collapse");
            var area = Overlay.WorkArea(card);
            card.Top = area.Bottom - card.Height;
            card.ShowAnswer(true);
            await card.Dispatcher.InvokeAsync(card.UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(Math.Abs(card.Height - finished) < 1 && card.Top + card.Height <= area.Bottom &&
                card.Explanation.Opacity == 1 && !card.Explanation.HasAnimatedProperties,
                "Reduced motion left an animation active or went off-screen");
            Console.WriteLine($"PASS WPF height: {height:F0} -> {card.ActualHeight:F0} DIP; rapid reversal, reduced motion and work area");
            Require(card.IsActive && mock.Lines.Single() == "We decided to call it a day." &&
                HasPhrase(main), "Restored study did not activate");
            var answer = Answer(main);
            Require(VideoWindow.Describe(source.Handle) == source && video.IsVisible, "Owned video no longer available");
            if (ownsForeground)
                Require(VideoWindow.GetForegroundWindow() == new WindowInteropHelper(card).Handle,
                    "Test card did not own the foreground before Esc");
            var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(card), 0, Key.Escape)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            card.Explanation.RaiseEvent(escape);
            Require(escape.Handled && main.Reading == null, "Reading card did not handle Esc");
            if (ownsForeground)
                await Until(() => VideoWindow.GetForegroundWindow() == source.Handle, "reading card Esc return");
            Console.WriteLine(ownsForeground ? "PASS Esc returned foreground to the owned video" :
                "SKIP desktop foreground assertion: the fixture did not own the foreground before dispatch");
            menu[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(main.IsVisible && mock.Lines.Count == 1 && Answer(main) == answer, "Tray restore resent or lost the study");
            Hide();
            menu[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(Answer(main) == answer && mock.CatalogRequests == 1, "Duplicate discovery or lost study");
            main.HandleShortcut(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None);
            Require(main.IsVisible && main.WindowState == WindowState.Minimized, "Esc should minimize, not hide");
            menu[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            main.Follow.Extraction.Choose(false);
            FollowCheck.PickWindow(main, source);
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
            Console.WriteLine("PASS shortcut handler -> anchored card, first streamed meaning, full view, hidden follow teardown, cancel");
            main.OnFollowShortcut(source);
            await Until(() => main.Follow.History.Current != null, "follow from tray");
            Require(main.FollowPanel?.IsVisible == true, "Follow must not run invisibly");
            menu[^1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => !IconPresent() && !Application.Current.Windows.Cast<Window>().Contains(main), "tray quit");
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(!main.Follow.Live && main.FollowPanel == null, "Tray quit left capture running");
            using var released = registerShortcut ? new StudyShortcut((HwndSource)PresentationSource.FromVisual(video), new VideoChord(7, f24), () => { }) : null;
            Console.WriteLine("PASS quit from hidden state, shell icon removed; " +
                (registerShortcut ? "registration reacquired" : "no global registration"));
        }
        finally
        {
            if (main.Tray is { } tray && Application.Current.Windows.Cast<Window>().Contains(main))
                tray.Menu.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            video.Close();
            store.Save(null);
        }
    }
}
