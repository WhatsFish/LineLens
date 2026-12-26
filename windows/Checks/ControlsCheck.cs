using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LineLens;
using static StudyCheck;

internal static class ControlsCheck
{
    private sealed class Registration(Action release) : IDisposable
    {
        public void Dispose() => release();
    }

    public static async Task RunAsync(string? directory)
    {
        var folder = Directory.CreateTempSubdirectory("LineLens-controls-");
        var video = new SampleWindow { ShowActivated = false, ShowInTaskbar = false };
        await using var mock = new MockTutor();
        await mock.StartAsync();
        video.Show();
        var target = Program.Target(video);
        var registered = new Dictionary<VideoChord, Action>();
        var blocked = new HashSet<VideoChord>();
        IDisposable Register(VideoChord chord, Action action)
        {
            if (blocked.Contains(chord) || !registered.TryAdd(chord, action)) throw new Win32Exception(1409);
            return new Registration(() => registered.Remove(chord));
        }
        string copied = "";
        var store = new SettingsStore(Path.Combine(folder.FullName, "test.dat"));
        var model = ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address);
        var settingsFile = Path.Combine(folder.FullName, "extraction.json");
        MainWindow Create(string? discovery = null)
        {
            var session = new FollowSession(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return ""; }, folder.FullName);
            var window = new MainWindow(store, () => target, discovery, text => copied = text, () => [target],
                folder.FullName, Register, session) { ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            return window;
        }
        var main = Create();
        async Task CloseMain()
        {
            await main.Book.InitializeAsync();
            main.Close();
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            await main.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(registered.Count == 0, "Shortcut registration survived close");
        }
        MenuItem OpenPicker()
        {
            main.WindowState = WindowState.Normal;
            Click(main.FollowToggle);
            return main.FollowToggle.ContextMenu.Items.OfType<MenuItem>().Single(item => item.IsCheckable);
        }
        void Pick()
        {
            var menu = main.FollowToggle.ContextMenu;
            Click(menu.Items.OfType<MenuItem>().Single(item => !item.IsCheckable));
            menu.IsOpen = false;
        }
        async Task Stop()
        {
            main.OnFollowShortcut(null);
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            await main.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            main.FollowPanel!.Close();
        }
        async Task Caption(string text)
        {
            Require(main.Follow.Live, "Missing live session");
            main.Follow.RecordStudy(target, text);
            await main.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
        }
        try
        {
            Require(main.ShortcutLabel.Text == "Alt+1" && main.FollowHint.Text == "Alt+2" &&
                main.Follow.Extraction.Enabled && !File.Exists(settingsFile), "Unexpected initial defaults");
            registered[VideoChord.Follow]();
            var panel = main.FollowPanel!;
            await Caption("This caption must stay local.");
            Require(!main.Follow.Learning.Enabled && panel.OptIn.IsChecked == false &&
                panel.LearningHint.Text.Contains("未连接") && mock.Batches.IsEmpty, "No model advertised extraction");
            Configure(main, mock);
            await Caption("Not even after saving.");
            Require(!main.Follow.Learning.Enabled && mock.Batches.IsEmpty, "Settings silently enabled extraction");
            await Stop();
            await CloseMain();
            store.Save(null);
            main = Create(mock.Address);
            registered[VideoChord.Follow]();
            await Until(() => main.ModelName.Text == model.Model, "discovery");
            await Caption("Not after discovery either.");
            Require(!main.Follow.Learning.Enabled && !main.Follow.Learning.Used && mock.Batches.IsEmpty,
                "Discovery activated a session started offline");
            await Stop();
            Require(OpenPicker().IsChecked && !main.Follow.Live && mock.Batches.IsEmpty, "Picker did not reflect default");
            await Shot(main.FollowToggle.ContextMenu, directory, "Picker");
            Pick();
            panel = main.FollowPanel!;
            Require(panel.OptIn.IsChecked == true && main.Follow.Learning.Enabled && mock.Batches.IsEmpty,
                "Picker default failed or submitted the previous session");
            await Caption("The first new caption.");
            Require(mock.Batches.Single().SequenceEqual(["The first new caption."]), "Default did not send just the new caption");
            await Shot((FrameworkElement)panel.Content, directory, "Follow");
            LearningUiCheck.Toggle(panel.OptIn);
            await Caption("Nothing to extract now.");
            Require(!new ExtractionPreference(folder.FullName).Enabled && mock.Batches.Count == 1, "Header off not saved");
            await Stop();
            var preference = OpenPicker();
            Require(!preference.IsChecked, "Picker ignored header");
            Pick();
            await Caption("Another local session.");
            Require(!main.Follow.Learning.Used && mock.Batches.Count == 1, "Disabled picker sent text");
            await Stop();
            await CloseMain();
            store.Save(model);
            main = Create();
            await Shot((FrameworkElement)main.Content, directory, "Home");
            registered[VideoChord.Follow]();
            await Caption("After restarting, still local.");
            Require(!main.Follow.Learning.Enabled && mock.Batches.Count == 1, "Restart or hotkey ignored off");
            await Stop();
            await Until(() => main.Standby is { IsVisible: true }, "standby");
            Require(Equals(main.Standby!.Study.Content, "精读  Alt+1") && Equals(main.Standby.Follow.Content, "跟看  Alt+2"),
                "Incorrect standby shortcuts");
            Click(main.Standby!.Follow);
            await Caption("Not this old line.");
            await Caption("Only the current line.");
            Require(mock.Batches.Count == 1, "Standby ignored off");
            LearningUiCheck.Toggle(main.FollowPanel!.OptIn);
            await main.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(mock.Batches.Count == 2 && mock.Batches.Last().SequenceEqual(["Only the current line."]) &&
                new ExtractionPreference(folder.FullName).Enabled, "Manual re-enable replayed private history");
            Configure(main, mock);
            await Caption("Keep this out of the replacement service.");
            Require(mock.Batches.Count == 2 && !main.Follow.Learning.Enabled && main.Follow.Extraction.Enabled,
                "Service change resumed extraction or changed preference");
            await Stop();
            await CloseMain();
            store.Save(model);
            main = Create();
            registered[VideoChord.Follow]();
            await Caption("Fresh after switching on.");
            Require(mock.Batches.Count == 3 && mock.Batches.Last().Single() == "Fresh after switching on.",
                "Re-enable did not persist across restart");
            await Stop();
            preference = OpenPicker();
            preference.IsChecked = false;
            Click(preference);
            main.FollowToggle.ContextMenu.IsOpen = false;
            Require(!main.Follow.Live && !new ExtractionPreference(folder.FullName).Enabled, "Picker choice not saved");
            main.WindowState = WindowState.Minimized;
            await Until(() => main.Standby is { IsVisible: true }, "standby after preference");
            Click(main.Standby!.Follow);
            await Caption("Off via picker.");
            Require(!main.Follow.Learning.Enabled && mock.Batches.Count == 3, "Picker off did not affect standby");
            await Stop();
            preference = OpenPicker();
            preference.IsChecked = true;
            Click(preference);
            Pick();
            mock.Extract = (_, _) => Task.FromResult("invalid");
            await Caption("Recoverable error.");
            Require(main.Follow.Learning.Error != null && main.FollowPanel!.Retry.IsVisible, "Missing extraction error");
            mock.Extract = (_, _) => Task.FromResult("""[{"quote":"not in the source","index":0,"kind":"短语","meaning":"无关"}]""");
            Click(main.FollowPanel!.Retry);
            await main.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(main.Follow.Learning is { Error: null, PendingCount: 0, SkippedCount: 1 } &&
                main.FollowPanel.LearningHint.Text.Contains("已跳过") && !main.FollowPanel.Retry.IsVisible &&
                !main.FollowPanel.ExtractionNotice.IsVisible, "Skipped quote left an error or retry visible");
            await Shot((FrameworkElement)main.FollowPanel.Content, directory, "Skipped");
            mock.Extract = (_, _) => Task.FromResult("""[{"quote":"take turns","index":0,"kind":"短语","meaning":"轮流"}]""");
            await Caption("We can take turns.");
            Require(main.Follow.Learning.Review.Single().Point.Quote == "take turns" &&
                !main.FollowPanel.LearningHint.Text.Contains("跳过") && main.Follow.History.Lines.Count == 2,
                "A miss poisoned a newer valid highlight or discarded history");
            await Shot((FrameworkElement)main.FollowPanel.Content, directory, "Recovered");
            main.FollowPanel!.Close();
            Require(new ExtractionPreference(folder.FullName).Enabled, "Error or close rewrote the preference");
            Console.WriteLine("PASS picker, header, hotkey, standby, restart, no model, discovery, service change, no history replay, error and close");

            main.WindowState = WindowState.Normal;
            main.Result.Text = "We chose another word.";
            Require(!main.HandleShortcut(Key.D, ModifierKeys.Control) && !main.HandleShortcut(Key.Enter, ModifierKeys.Control)
                && main.Lookup.ContextMenu == null && mock.Requests.IsEmpty, "Removed study or word key acted");
            Click(main.Study);
            await Until(() => main.CopyNotes.IsEnabled, "study button");
            main.Result.Select(0, 2);
            Require(ApplicationCommands.Copy.CanExecute(null, main.Result), "Standard copy unavailable");
            Require(!main.HandleShortcut(Key.C, ModifierKeys.Control | ModifierKeys.Shift) && copied == "" &&
                !main.HandleShortcut(Key.C, ModifierKeys.Control), "Removed copy key or intercepted standard Ctrl+C");
            Click(main.CopyNotes);
            Require(copied.StartsWith(main.Result.Text) && mock.Requests.Count == 1, "Copy button");
            await WordCheck.ChooseAsync(main, "word");
            await Until(() => main.CopyNotes.IsEnabled, "word button");
            Require(mock.Lookups.Single().Focus == "word", "Word button submitted wrong term");
            Click(main.Lookup);
            Require(main.HandleShortcut(Key.Escape, ModifierKeys.None) && main.Lookup.ContextMenu is not { IsOpen: true } &&
                main.WindowState == WindowState.Normal, "Esc closed the app before the lookup menu");
            await CloseMain();
            blocked.Add(VideoChord.Follow);
            main = Create();
            Require(main.ShortcutLabel.Text == "Ctrl+1" && main.FollowHint.Text == "Ctrl+2" &&
                registered.Keys.ToHashSet().SetEquals([VideoChord.AlternateStudy, VideoChord.AlternateFollow]), "Mixed fallback labels");
            var settings = new SettingsWindow(store, null) { Owner = main };
            settings.Show();
            settings.Shortcuts.IsExpanded = true;
            await Until(() => settings.ShortcutRows.Children.Count == 2, "two video actions only");
            var firstRow = (StackPanel)settings.ShortcutRows.Children[0];
            var modifiers = (ComboBox)firstRow.Children[1];
            var key = (ComboBox)firstRow.Children[2];
            Require(modifiers.Items.Count == 2 && Equals(modifiers.SelectedItem, "Ctrl"), "Unexpected default picker choices");
            modifiers.SelectedItem = "Alt";
            key.SelectedItem = '2';
            Click((Button)firstRow.Children[3]);
            Require(main.ShortcutLabel.Text == "Ctrl+1" && Equals(modifiers.SelectedItem, "Ctrl") && Equals(key.SelectedItem, '1'),
                "Rejected pair leaked into the picker");
            key.SelectedItem = '5';
            Click((Button)firstRow.Children[3]);
            Require(main.ShortcutLabel.Text == "Ctrl+5" && main.FollowHint.Text == "Ctrl+2", "Picker failed to apply");
            settings.Close();
            await CloseMain();
            blocked.Clear();
            main = Create();
            Require(main.ShortcutLabel.Text == "Ctrl+5" && main.FollowHint.Text == "Ctrl+2", "Fallback partner lost on restart");
            await CloseMain();
            File.Delete(Path.Combine(folder.FullName, "shortcuts.json"));
            blocked.UnionWith([VideoChord.Follow, VideoChord.AlternateStudy]);
            main = Create();
            Require(registered.Count == 0 && main.ShortcutError.IsVisible && main.FollowError.IsVisible &&
                main.ShortcutLabel.Text == "" && main.FollowHint.Text == "" && main.FollowToggle.IsEnabled, "Conflict labels");
            bool opened = false;
            _ = main.Dispatcher.InvokeAsync(() =>
            {
                var dialog = main.OwnedWindows.OfType<SettingsWindow>().Single();
                opened = dialog.Shortcuts.IsExpanded && dialog.ShortcutRows.Children.Count == 2;
                dialog.Close();
            });
            Click(main.ShortcutError);
            Require(opened, "Conflict action did not open shortcut settings");
            await Shot((FrameworkElement)main.Content, directory, "Conflict");
            Console.WriteLine("PASS no extra application shortcuts, working study/lookup/copy buttons and conflict settings entry");
        }
        finally
        {
            if (main.IsLoaded) await CloseMain();
            video.Close();
            folder.Delete(true);
        }
    }

    private static async Task Shot(FrameworkElement root, string? directory, string name)
    {
        if (directory == null) return;
        await Task.Delay(350);
        await root.Dispatcher.InvokeAsync(root.UpdateLayout, DispatcherPriority.ApplicationIdle);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bounds = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            if (name is "Home" or "Conflict") dc.DrawRectangle(Brushes.White, null, bounds);
            dc.DrawRectangle(new VisualBrush(root) { AutoLayoutContent = false }, null, bounds);
        }
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Open(Path.Combine(directory, name + ".png"), FileMode.CreateNew);
        png.Save(output);
    }
}
