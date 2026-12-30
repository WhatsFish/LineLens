using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LineLens;
using static StudyCheck;

internal static class ViewingCheck
{
    private sealed class Lease(Action release) : IDisposable
    {
        public void Dispose() => release();
    }

    public static void CheckBindings()
    {
        var temp = Directory.CreateTempSubdirectory("LineLens-keys-");
        var busy = new HashSet<VideoChord>();
        var live = new HashSet<VideoChord>();
        IDisposable Register(VideoChord chord, Action action)
        {
            if (busy.Contains(chord) || !live.Add(chord)) throw new Win32Exception(1409);
            return new Lease(() => Require(live.Remove(chord), "Double release"));
        }
        VideoBindings New(string? folder = null) => new(folder, Register, () => { }, () => { });
        try
        {
            var alt1 = new VideoChord(1, '1');
            var alt2 = new VideoChord(1, '2');
            var ctrl1 = new VideoChord(2, '1');
            var ctrl2 = new VideoChord(2, '2');
            using (var keys = New())
            {
                keys.Start();
                Require(live.SetEquals([alt1, alt2]), "Preferred pair missing");
            }
            foreach (var occupied in new[] { alt1, alt2 })
            {
                busy.Clear();
                busy.Add(occupied);
                using var keys = New();
                keys.Start();
                Require(live.SetEquals([ctrl1, ctrl2]) && keys.Study == ctrl1 && keys.Follow == ctrl2,
                    "Partial registration survived fallback");
            }
            busy.Add(ctrl2);
            using (var keys = New())
            {
                keys.Start();
                Require(live.Count == 0 && keys.StudyError == 1409 && keys.FollowError == 1409,
                    "Double conflict retained a partial binding");
            }
            busy.Remove(ctrl2);
            var custom = new VideoChord(1, '4');
            using (var keys = New(temp.FullName))
            {
                keys.Start();
                keys.Change(true, custom);
                Require(live.SetEquals([custom, ctrl2]), "Edited fallback lost active partner");
            }
            busy.Clear();
            using (var keys = New(temp.FullName))
            {
                keys.Start();
                Require(live.SetEquals([custom, ctrl2]), "Restart silently changed saved pair");
                keys.Change(false, new VideoChord(3, 'K'));
            }
            busy.Add(custom);
            using (var keys = New(temp.FullName))
            {
                keys.Start();
                Require(keys.Study == custom && keys.StudyError == 1409 && live.SetEquals([new VideoChord(3, 'K')]),
                    "Explicit shortcut overwritten on conflict");
            }
            busy.Clear();
            string invalid = Path.Combine(temp.FullName, "not-a-folder");
            File.WriteAllText(invalid, "test");
            using (var keys = New(invalid))
            {
                keys.Start();
                try { keys.Change(true, custom); throw new InvalidOperationException("Save failure ignored"); }
                catch (StudyException) { }
                Require(live.SetEquals([alt1, alt2]), "Save failure lost old key or leaked tentative key");
            }
            Require(live.Count == 0, "Leaked bindings");
            Console.WriteLine("PASS single-hand pairs, either conflict, rollback, both unavailable, custom restart and failed persistence");
        }
        finally { temp.Delete(true); }
    }

    public static int Startup()
    {
        var start = Process.GetCurrentProcess().StartTime;
        var temp = Directory.CreateTempSubdirectory("LineLens-startup-");
        var app = new Application();
        var main = new MainWindow(new SettingsStore(Path.Combine(temp.FullName, "test.dat")), null, dataFolder: temp.FullName)
            { ShowActivated = false, ShowInTaskbar = false };
        main.ContentRendered += async (_, _) =>
        {
            await main.Dispatcher.InvokeAsync(() => Click(main.TryLine), DispatcherPriority.Input);
            Require(main.Study.IsEnabled && main.Result.Text.Contains("lukewarm"), "Editor not usable");
            Console.WriteLine($"Cold process to first rendered editor action: {(DateTime.Now - start).TotalMilliseconds:F1} ms");
            await main.Book.InitializeAsync();
            main.Close();
        };
        try { return app.Run(main); }
        finally { temp.Delete(true); }
    }

    public static async Task RunAsync(string? directory)
    {
        var folder = Directory.CreateTempSubdirectory("LineLens-viewing-");
        var bindings = new Dictionary<VideoChord, Action>();
        IDisposable Register(VideoChord chord, Action handler)
        {
            if (chord == new VideoChord(1, '9') || !bindings.TryAdd(chord, handler))
                throw new Win32Exception(1409);
            return new Lease(() => bindings.Remove(chord));
        }
        await using var mock = new MockTutor();
        await mock.StartAsync();
        mock.ContinueStream.TrySetResult();
        var video = new SampleWindow();
        video.Show();
        var target = Program.Target(video);
        var main = new MainWindow(new SettingsStore(Path.Combine(folder.FullName, "test.dat")), () => target, mock.Address,
            _ => throw new Exception("Unexpected copy"), () => [target], folder.FullName, Register,
            UiCapture.Sample(video, folder.FullName));
        async Task Shot(Window window, string name)
        {
            await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            if (directory != null) await Program.ScreenshotAsync(window, Path.Combine(directory, name + ".png"));
        }
        try
        {
            main.Show();
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "model discovery");
            SetPermission(main, true);
            var keys = main.Bindings!;
            Require(keys.Study == new VideoChord(1, '1') && keys.Follow == new VideoChord(1, '2') &&
                bindings.Count == 2 && main.ShortcutLabel.Text == "Alt+1" && main.FollowHint.Text == "Alt+2", "Default shortcuts");
            var study = new VideoChord(2, '1');
            var follow = new VideoChord(2, '2');
            var dialog = new SettingsWindow(new SettingsStore(Path.Combine(folder.FullName, "dialog.dat")), null) { Owner = main };
            dialog.Show();
            dialog.Shortcuts.IsExpanded = true;
            await Until(() => dialog.ShortcutRows.Children.Count == 2, "shortcut picker");
            foreach (var chord in new[] { study, follow })
            {
                var row = (StackPanel)dialog.ShortcutRows.Children[chord == study ? 0 : 1];
                ((ComboBox)row.Children[1]).SelectedItem = "Ctrl";
                ((ComboBox)row.Children[2]).SelectedItem = chord.Key;
                Click((Button)row.Children[3]);
            }
            await Shot(dialog, "Shortcuts");
            dialog.Close();
            foreach (var conflict in new[] { follow, new VideoChord(1, '9') })
            {
                try { keys.Change(true, conflict); throw new Exception("Conflict accepted"); }
                catch (StudyException) { }
            }
            Require(bindings.Count == 2 && bindings.ContainsKey(study) && bindings.ContainsKey(follow) &&
                main.ShortcutLabel.Text == "Ctrl+1" && main.FollowHint.Text == "Ctrl+2", "Conflict lost old shortcuts");
            main.WindowState = WindowState.Minimized;
            await Until(() => main.Standby is { IsVisible: true }, "standby");
            var bar = main.Standby!;
            bar.Left = SystemParameters.WorkArea.Left + 100;
            bar.Top = SystemParameters.WorkArea.Top + 100;
            await Shot(bar, "Standby");
            Click(bar.Study);
            await Until(() => main.Reading != null && main.CopyNotes.IsEnabled, "study from standby");
            Require(!bar.IsVisible && Math.Abs(bar.Left - main.Reading!.Left) <= 1 &&
                Math.Abs(bar.Top - main.Reading.Top) <= 1, "Standby lost its position");
            main.HandleShortcut(Key.Escape, ModifierKeys.None);
            Require(bar.IsVisible && main.Reading == null, "Esc did not restore standby");
            Click(bar.Dismiss);
            bindings[study]();
            await Until(() => main.Reading != null && main.CopyNotes.IsEnabled, "hidden study");
            main.HandleShortcut(Key.Escape, ModifierKeys.None);
            Require(!bar.IsVisible && main.Reading == null, "Hidden standby resurfaced");
            main.WindowState = WindowState.Normal;
            main.WindowState = WindowState.Minimized;
            await Until(() => bar.IsVisible, "minimize restores standby");
            Click(bar.Follow);
            await Until(() => main.Follow.History.Current != null, "local follow");
            var panel = main.FollowPanel!;
            await Until(() => mock.Batches.Count == 1 && !main.Follow.Learning.Busy, "standby default extraction");
            Require(!bar.IsVisible && main.Follow.Learning.Enabled && panel.OptIn.IsChecked == true,
                "Standby did not apply the default preference");
            await Shot(panel, "Follow");
            Click(panel.LiveCard);
            await Until(() => main.Reading != null && main.CopyNotes.IsEnabled, "direct caption study");
            main.HandleShortcut(Key.Escape, ModifierKeys.None);
            Require(panel.IsVisible && !bar.IsVisible && main.Reading == null, "Esc must leave only follow");
            bindings[follow]();
            Require(!main.Follow.Live && !bar.IsVisible && panel.ReviewPane.IsVisible, "Stop must show only the learning review");
            Click(panel.Expand);
            Require(panel.HistoryList.IsVisible && !bar.IsVisible, "History and standby overlap");
            panel.Close();
            Require(bar.IsVisible && mock.Batches.Count == 1 && main.Follow.Extraction.Enabled,
                "Closing last panel lost standby, resent a caption or changed the preference");
            Click(bar.Home);
            Require(!bar.IsVisible && main.WindowState == WindowState.Normal, "Home did not hide standby");
            main.Close();
            Require(bindings.Count == 0, "Leaked shortcut handler");
            using var reopened = new VideoBindings(folder.FullName, Register, () => { }, () => { });
            reopened.Start();
            Require(reopened.Study == study && reopened.Follow == follow, "Bindings not persisted");
            Console.WriteLine("PASS simulated hotkey conflicts and persistence, real WPF standby position, hidden state, focus transitions, follow and history");
        }
        finally
        {
            if (main.IsLoaded) main.Close();
            await main.Follow.Completion;
            video.Close();
            folder.Delete(true);
        }
    }
}
