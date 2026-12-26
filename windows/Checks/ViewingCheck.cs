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
            if (chord == VideoChord.Study || chord == new VideoChord(1, '9') || !bindings.TryAdd(chord, handler))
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
            _ => throw new Exception("Unexpected copy"), () => [target], folder.FullName, Register);
        async Task Shot(Window window, string name)
        {
            await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            if (directory != null) await Program.ScreenshotAsync(window, Path.Combine(directory, name + ".png"));
        }
        try
        {
            main.Show();
            await Until(() => main.ModelName.Text == ModelSettings.DefaultModel, "model discovery");
            var keys = main.Bindings!;
            Require(main.UsesAlternate && keys.Study == new VideoChord(7, 'L') && bindings.Count == 2, "Auto fallback");
            var study = new VideoChord(1, '1');
            var follow = new VideoChord(1, '2');
            var dialog = new SettingsWindow(new SettingsStore(Path.Combine(folder.FullName, "dialog.dat")), null) { Owner = main };
            dialog.Show();
            dialog.Shortcuts.IsExpanded = true;
            await Until(() => dialog.ShortcutRows.Children.Count == 2, "shortcut picker");
            foreach (var chord in new[] { study, follow })
            {
                var row = (StackPanel)dialog.ShortcutRows.Children[chord == study ? 0 : 1];
                ((ComboBox)row.Children[1]).SelectedItem = "Alt";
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
                main.ShortcutLabel.Text == "Alt+1" && main.FollowHint.Text == "Alt+2", "Conflict lost old shortcuts");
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
            Require(!bar.IsVisible && !main.Follow.Learning.Enabled && mock.Batches.IsEmpty, "Follow auto enabled or overlaps standby");
            await Shot(panel, "Follow");
            Click(panel.LiveCard);
            await Until(() => main.Reading != null && main.CopyNotes.IsEnabled, "direct caption study");
            main.HandleShortcut(Key.Escape, ModifierKeys.None);
            Require(panel.IsVisible && !bar.IsVisible && main.Reading == null, "Esc must leave only follow");
            bindings[follow]();
            Require(!main.Follow.Live && !bar.IsVisible && panel.HistoryList.IsVisible, "History and standby overlap");
            panel.Close();
            Require(bar.IsVisible && mock.Batches.IsEmpty, "Closing last panel lost standby");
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
