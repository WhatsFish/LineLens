using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LineLens;
using static StudyCheck;

internal static class FollowCheck
{
    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    public static async Task CheckCoreAsync()
    {
        var history = new CaptionHistory();
        var now = DateTimeOffset.Now;
        foreach (var text in new[] { "We decided to call", "We decided to call it a day.",
            "WE decided to call it a day!", "to call it a day.", "We decxded to call it a day.",
            "We decded to call it a day.", "", "We decided to call it a day." })
            history.Record(text, now);
        Require(history.Lines.Count == 1 && history.Current?.Text == "We decided to call it a day.",
            "Partial, shortened, punctuation or one-glyph frames were duplicated");
        history.Record("", now);
        Require(history.Current == null && history.Lines.Count == 1, "Blank should only clear current");
        history.Record("We decided to call", now.AddSeconds(9));
        Require(history.Lines.Count == 2, "An old partial was treated as the current frame");
        history.Clear();
        history.Record("before the meeting.", now);
        history.Record("Call me before the meeting.", now);
        Require(history.Lines.Count == 1 && history.Current?.Text.StartsWith("Call me") == true, "Missing lead-in");
        foreach (string value in new[] { "12", "120", "121", "12.1" }) history.Record($"The requested total was {value}", now);
        Require(history.Lines.Count == 5, "Distinct amounts merged");
        history.Clear();
        for (int i = 0; i < 15; i++) history.Record($"The answer is {i}.", now.AddSeconds(i));
        var chosen = history.Lines[11];
        Require(history.Context(history.Lines[0]) == "" &&
            history.Context(chosen) == string.Join("\n", Enumerable.Range(3, 8).Select(i => $"The answer is {i}.")),
            "Context must contain only the nearest eight earlier captions");
        history.Clear();
        bool rejected = false;
        try { history.Context(chosen); }
        catch (InvalidOperationException) { rejected = true; }
        Require(rejected, "A previous session's selection survived reset");

        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recorded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int pending = 0, calls = 0;
        var session = new FollowSession(async (source, _) =>
        {
            Require(Interlocked.Increment(ref pending) == 1, "Overlapping reads");
            calls++;
            if (source.Handle == 1)
            {
                first.SetResult();
                await release.Task;
            }
            Interlocked.Decrement(ref pending);
            return source.Title;
        });
        session.Changed += () =>
        {
            if (session.History.Current != null) recorded.TrySetResult();
        };
        session.Start(new VideoWindow(1, 1, "First session"));
        await first.Task.WaitAsync(TimeSpan.FromSeconds(3));
        session.Stop();
        session.Start(new VideoWindow(2, 2, "Second session"));
        await Task.Delay(35);
        Require(calls == 1 && session.History.Lines.Count == 0, "New session failed to wait for previous frame");
        release.SetResult();
        await recorded.Task.WaitAsync(TimeSpan.FromSeconds(3));
        session.Stop();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Require(!session.Live && session.History.Current == null && session.History.Lines.Single().Text == "Second session"
            && pending == 0 && calls == 2, "Stale result or a capture after stop");
        Console.WriteLine("PASS partial and noisy frames, changed numbers, strict context, delayed restart and cancellation");
    }

    public static async Task RunAsync(string? directory)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        mock.ContinueStream.TrySetResult();
        mock.FinishEntry.TrySetResult();
        var folder = Directory.CreateTempSubdirectory("LineLens-Follow-");
        var main = new MainWindow(new SettingsStore(Path.Combine(folder.FullName, "settings.dat")), null, mock.Address);
        try
        {
            main.Show();
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "mock discovery");
            await CheckSourceSwitchAsync(main, mock, directory);
            await CheckPlaybackAsync(main, mock, folder.FullName, directory);
            await CheckLifecycleAsync(main, mock);
        }
        finally
        {
            if (main.IsLoaded) main.Close();
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            folder.Delete(recursive: true);
        }
    }

    private static async Task CheckSourceSwitchAsync(MainWindow main, MockTutor mock, string? directory)
    {
        Click(main.Sample);
        var sourceA = Application.Current.Windows.OfType<SampleWindow>().Single();
        var sourceB = new SampleWindow
        {
            Title = "LineLens · 测试播放器 B · A very long video title for checking the active source and compact window layout"
        };
        sourceB.Captions.Text = "The second window is playing.";
        var size = new Size(main.Width, main.Height);
        try
        {
            sourceB.Show();
            var target = Program.Target(sourceB);
            const string edit = "Keep my unfinished correction here, even if I switch which video window I follow.";
            main.Result.Text = edit;
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            main.WindowState = WindowState.Minimized;
            main.OnFollowShortcut(target);
            await Until(() => main.Follow.History.Current?.Text == sourceB.Captions.Text, "shortcut target B");
            var panel = main.FollowPanel!;
            Require(main.WindowState == WindowState.Minimized && !panel.IsActive, "Follow took focus");
            main.WindowState = WindowState.Normal;
            main.ShowStudyShortcut(alternate: true);
            main.ShowFollowShortcut();
            await ShotAsync(main, directory, "Shortcut-active");
            Require(main.SourceLabel.Text == target.Title && Equals(main.SourceButton.ToolTip, target.ToString()) &&
                main.Result.Text == edit && main.Capture.IsEnabled, "Shortcut did not synchronize the selected window");
            CheckMinimumControls(main);
            main.ShowStudyShortcut(alternate: true, error: 1409);
            main.ShowFollowShortcut(error: 1409);
            await ShotAsync(main, directory, "Shortcut-conflict");
            CheckMinimumControls(main);
            Require(main.ShortcutError.IsVisible && main.FollowHint.IsVisible, "Shortcut conflict not visible");
            Click(panel.Expand);
            panel.Width = panel.MinWidth;
            panel.Height = panel.MinHeight;
            var lines = main.Follow.History.Lines;
            for (int i = 1; i <= 12; i++)
            {
                sourceB.Captions.Text = $"Take the train to platform {i}.";
                await Until(() => lines.Count == i + 1, "building live history");
            }
            var older = lines[3];
            var button = HistoryButton(panel, older);
            await panel.Dispatcher.InvokeAsync(panel.UpdateLayout, DispatcherPriority.ApplicationIdle);
            double y = button.TranslatePoint(new Point(), panel.HistoryList).Y;
            for (int i = 13; i <= 15; i++)
            {
                sourceB.Captions.Text = $"Take the train to platform {i}.";
                await Until(() => lines.Count == i + 1, "history arriving while scrolled");
            }
            await panel.Dispatcher.InvokeAsync(panel.UpdateLayout, DispatcherPriority.ApplicationIdle);
            double drift = Math.Abs(button.TranslatePoint(new Point(), panel.HistoryList).Y - y);
            Require(drift < 2 && button.DataContext == older && button.IsVisible, "Incoming lines shifted the scrolled history");
            mock.ExpectedPrevious = string.Join("\n", lines.Take(3).Select(line => line.Text));
            Click(button);
            await Until(() => main.CopyNotes.IsEnabled, "anchored history study");
            Require(mock.Lines.TryDequeue(out var sent) && sent == older.Text && mock.Lines.IsEmpty, "Studied the wrong row");
            mock.ExpectedPrevious = "";
            var scroll = Child<ScrollViewer>(panel.HistoryList) ?? throw new InvalidOperationException("Missing history scroll");
            scroll.ScrollToTop();
            await Until(() => panel.HistoryList.Items.Count == lines.Count, "return to latest history");
            Require(panel.HistoryList.Items[0] == lines[^1], "New lines did not appear at the top");
            Console.WriteLine($"PASS A -> B while minimized; edited sentence intact; scrolled history drift={drift:F1} DIP, exact row and context");
            main.OnFollowShortcut(null);
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(2));
            Click(main.FollowToggle);
            await Until(() => main.Follow.History.Current != null, "UI restart after shortcut");
            Require(main.Follow.Target == target && main.WindowState == WindowState.Minimized &&
                main.Result.Text.Length == 0, "Restart followed an earlier source or retained context");
            main.OnFollowShortcut(null);
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(2));
            main.WindowState = WindowState.Normal;
            await main.ReadCaptionAsync();
            Require(main.Result.Text == sourceB.Captions.Text && mock.Lines.IsEmpty, "Local capture returned to the wrong source");
        }
        finally
        {
            main.FollowPanel?.Close();
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(2));
            sourceA.Close();
            sourceB.Close();
            main.WindowState = WindowState.Normal;
            main.Width = size.Width;
            main.Height = size.Height;
            main.ShowStudyShortcut(alternate: true);
            main.ShowFollowShortcut();
        }
    }

    private static void CheckMinimumControls(MainWindow main)
    {
        Console.WriteLine($"Minimum size: reading height={main.Answer.ViewportHeight:F0}, source width={main.SourceLabel.ActualWidth:F0}");
        Require(main.Study.IsEnabled && main.FollowToggle.IsEnabled && main.Answer.ViewportHeight >= 170 &&
            main.SourceLabel.ActualWidth >= 80 && main.Status.ActualHeight >= 14, "Small-window content clipped");
    }

    private static async Task CheckPlaybackAsync(MainWindow main, MockTutor mock, string folder, string? directory)
    {
        string[] frames = ["Meet me at the station.", "We decided to call", "We decided to call\nit a day.",
            "", "Can we leave at noon?", "Please call the hotel.", "The train leaves at 12.", "The train leaves at 13.",
            "Settings", "Do you need a ticket?", "They just opened the gate.", "She was reluctant to call it a day.",
            "I will carry your suitcase.", "Wait for me by the door.", "Turn right at the bridge.", "We made it home."];
        var expected = frames.Where((_, i) => i is not (1 or 3 or 8)).Select(x => x.Replace('\n', ' ')).ToArray();
        var path = await VideoCheck.CreateVideoAsync(folder, TimeSpan.FromMilliseconds(1200), frames);
        var player = new MediaElement { LoadedBehavior = MediaState.Manual, IsMuted = true };
        var window = new Window { Title = "LineLens · 车站对话示例", Content = player, Width = 960, Height = 580 };
        var follow = main.Follow;
        var lines = follow.History.Lines;
        var clock = Stopwatch.StartNew();
        long last = 0, worstGap = 0;
        var heartbeat = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        heartbeat.Tick += (_, _) =>
        {
            long now = clock.ElapsedMilliseconds;
            worstGap = Math.Max(worstGap, now - last);
            last = now;
        };
        try
        {
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            player.MediaOpened += (_, _) => opened.TrySetResult();
            player.MediaEnded += (_, _) => ended.TrySetResult();
            player.MediaFailed += (_, e) => opened.TrySetException(e.ErrorException);
            window.Show();
            player.Source = new Uri(path);
            player.Play();
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var source = Program.Target(window);
            clock.Restart();
            heartbeat.Start();
            main.OnFollowShortcut(source);
            var panel = main.FollowPanel ?? throw new InvalidOperationException("Missing follow panel.");
            await Until(() => lines.Count >= 1, "first local frame");
            Require(!panel.IsActive && !main.IsActive && follow.Target == source, "The live panel took focus or retargeted");
            player.Pause();
            var paused = follow.History.Current;
            for (int i = 0; i < 10; i++)
            {
                await Task.Delay(500);
                Require(follow.Live && paused != null && follow.History.Current == paused &&
                    lines.Count == 1 && panel.StudyCurrent.IsEnabled, "Paused frame timed out, duplicated or cleared");
            }
            player.Play();
            window.Width = 1120;
            window.Height = 670;
            Console.WriteLine("PASS paused video remained current for 5 s; resuming at a new window size");
            await ShotAsync(panel, directory, "Follow-live");
            panel.Width = panel.MinWidth;
            panel.Height = panel.MinHeight;
            await Until(() => lines.Count >= 4, "early history");
            await ShotAsync(panel, directory, "Follow-small");
            var root = (FrameworkElement)panel.Content;
            var hint = panel.Hint.TranslatePoint(new Point(), root);
            Require(hint.Y + panel.Hint.ActualHeight <= root.ActualHeight + 1 && panel.Stop.IsEnabled &&
                panel.Hint.ActualHeight + 1 >= panel.Hint.DesiredSize.Height - panel.Hint.Margin.Top &&
                panel.CurrentLine.ActualHeight >= 20,
                $"Compact hint or controls clipped: required {hint.Y + panel.Hint.ActualHeight}, available {root.ActualHeight}");
            await Until(() => lines.Count >= 8, "midpoint history");
            await Until(() => lines.Count >= 10, "sufficient preceding lines");
            Require(mock.Lines.IsEmpty && mock.Lookups.IsEmpty, "Passive capture contacted the model");
            Click(panel.Expand);
            var chosen = lines[8];
            mock.ExpectedPrevious = string.Join("\n", expected.Take(8));
            SelectHistory(panel, chosen);
            await Until(() => main.CopyNotes.IsEnabled || main.Status.Text.Contains("HTTP"), "history study");
            Require(main.CopyNotes.IsEnabled && mock.Lines.Single() == chosen.Text, "History sent incorrect context");
            WordCheck.Choose(main, "reluctant");
            await Until(() => main.CopyNotes.IsEnabled, "history word with context");
            Require(mock.Lookups.Single() == (chosen.Text, "reluctant"), "Wrong historical word");
            Require(main.IsActive && !panel.Topmost, "Floating panel could cover the reading window");
            await ShotAsync(main, directory, "Follow-reading");
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            await ShotAsync(main, directory, "Follow-reading-small");
            Require(main.Answer.ViewportHeight >= 175 && main.Result.Text == chosen.Text, "Small reading window clipped");
            await ended.Task.WaitAsync(TimeSpan.FromSeconds(15));
            heartbeat.Stop();
            Require(follow.Live && main.Result.Text == chosen.Text && Answer(main).Contains("本句用法"),
                "New frames replaced a historical study");
            clock.Restart();
            main.OnFollowShortcut(null);
            await follow.Completion.WaitAsync(TimeSpan.FromSeconds(2));
            long stopTime = clock.ElapsedMilliseconds;
            var actual = lines.Select(c => c.Text).ToArray();
            int matches = expected.Intersect(actual).Count(), duplicates = actual.Length - actual.Distinct().Count();
            Console.WriteLine($"Follow MP4: {matches}/{expected.Length} exact; duplicates={duplicates}; unexpected={actual.Except(expected).Count()}; maximum UI tick gap={worstGap}ms; drained in {stopTime}ms");
            Require(actual.SequenceEqual(expected), $"Unexpected synthetic history: {string.Join(" / ", actual)}");
            Require(!follow.Live && stopTime < 1000 && worstGap < 650, "Unresponsive capture or stop");
            panel.Width = panel.MinWidth;
            panel.Height = panel.MinHeight;
            await ShotAsync(panel, directory, "Follow-history");
            Require(panel.HistoryList.ActualHeight >= 150, "History too short at minimum size");
        }
        finally
        {
            heartbeat.Stop();
            follow.Stop();
            player.Close();
            window.Close();
        }
    }

    private static async Task CheckLifecycleAsync(MainWindow main, MockTutor mock)
    {
        var session = main.Follow;
        var panel = main.FollowPanel!;
        var lines = session.History.Lines;
        mock.ExpectedPrevious = "";
        SelectHistory(panel, lines[0]);
        await Until(() => main.CopyNotes.IsEnabled, "study after stop");
        Require(mock.Lines.Last() == lines[0].Text, "First line has no context");
        mock.ExpectedPrevious = string.Join("\n", lines.Take(3).Select(l => l.Text));
        SelectHistory(panel, lines[3]);
        await Until(() => main.CopyNotes.IsEnabled, "older line with context");
        mock.ExpectedPrevious = "";
        main.Result.Text = "I edited this sentence.";
        Click(main.Study);
        await Until(() => main.CopyNotes.IsEnabled, "edited line clears context");
        panel.Close();
        var now = DateTimeOffset.Now;
        for (int i = 0; i < 120; i++)
            session.History.Record($"Practice line {i}: please wait for the train before crossing the bridge.", now.AddSeconds(i));
        session.History.Record("", now.AddMinutes(2));
        Click(main.History);
        Require(main.FollowPanel?.HistoryList.Items.Count == lines.Count, "In-memory history did not reopen");
        panel = main.FollowPanel!;
        panel.Width = panel.MinWidth;
        panel.Height = panel.MinHeight;
        mock.ExpectedPrevious = string.Join("\n", lines.Skip(32).Take(8).Select(l => l.Text));
        SelectHistory(panel, lines[40]);
        await Until(() => main.CopyNotes.IsEnabled, "virtualized history selection");
        Require(mock.Lines.Last() == lines[40].Text, "Virtualized row lost its identity");
        mock.ExpectedPrevious = "";
        Click(main.Sample);
        var sample = Application.Current.Windows.OfType<SampleWindow>().Single();
        await Task.Delay(350);
        int beforeCapture = mock.Lines.Count;
        await main.ReadCaptionAsync();
        Require(mock.Lines.Count == beforeCapture, "Manual OCR sent text");
        Click(main.Study);
        await Until(() => main.CopyNotes.IsEnabled, "unrelated capture clears context");
        int requests = mock.Lines.Count;
        Click(main.FollowToggle);
        await Until(() => lines.Count == 1 && lines[0].Text == "We decided to call it a day.", "fresh session");
        var title = sample.Title;
        sample.Title = "Changed test page";
        sample.Captions.Text = "This must never be recorded.";
        await Until(() => session.Status.Contains("标题"), "pause after title change");
        Require(session.Live && session.History.Current == null && lines.Count == 1, "Changed title was captured");
        sample.Hide();
        await Until(() => session.Status.Contains("恢复"), "pause when hidden");
        sample.Title = title;
        sample.Captions.Text = "See you tomorrow.";
        sample.Show();
        await Until(() => lines.Count == 2, "resume same source");
        Require(lines[1].Text == "See you tomorrow.", "Wrong target after restore");
        sample.WindowState = WindowState.Minimized;
        await Until(() => session.Status.Contains("恢复") && session.History.Current == null, "pause when minimized");
        sample.WindowState = WindowState.Normal;
        await Until(() => session.History.Current == lines[1], "restore after minimizing");
        sample.Close();
        await Until(() => !session.Live, "stop after window closure");
        Require(lines.Count == 2 && session.Status.Contains("关闭") && mock.Lines.Count == requests,
            "Source lifecycle lost history or generated a request");
        Click(main.Sample);
        sample = Application.Current.Windows.OfType<SampleWindow>().Single();
        sample.Captions.Text = "Delayed.";
        await Task.Delay(300);
        Click(main.FollowToggle);
        await Until(() => session.History.Current?.Text == "Delayed.", "restart");
        Click(main.FollowPanel!.StudyCurrent);
        await Until(() => Answer(main).Contains("正在模拟"), "pending history study");
        Click(main.FollowPanel.Stop);
        await mock.Aborted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Require(!session.Live && !main.CopyNotes.IsEnabled, "Stop did not cancel pending history study");
        sample.Captions.Text = "Back at the station.";
        Click(main.FollowToggle);
        await Until(() => session.History.Current?.Text == "Back at the station.", "restart during cancellation");
        await Task.Delay(800);
        Require(main.Result.Text.Length == 0 && string.IsNullOrWhiteSpace(Answer(main)) &&
            !main.CopyNotes.IsEnabled, "Stale study survived restart");
        main.FollowPanel!.Close();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Require(!session.Live && main.FollowPanel == null, "Capture survived closing the overlay");
        Click(main.FollowToggle);
        await Until(() => session.History.Current != null, "start from UI");
        Click(main.FollowPanel!.Stop);
        Require(!session.Live, "Stop button failed");
        Click(main.FollowToggle);
        main.Close();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Require(!session.Live && main.FollowPanel == null && mock.Lines.Count == requests + 1, "Background capture after app close");
        Console.WriteLine("PASS 133 rows, edited/unrelated context, title, hide, minimize, restore, target close, cancellation, restart, panel and app shutdown");
    }

    private static void SelectHistory(FollowWindow panel, Caption caption) => Click(HistoryButton(panel, caption));

    private static Button HistoryButton(FollowWindow panel, Caption caption)
    {
        panel.HistoryList.ScrollIntoView(caption);
        panel.HistoryList.UpdateLayout();
        var container = panel.HistoryList.ItemContainerGenerator.ContainerFromItem(caption)
            ?? throw new InvalidOperationException("Caption is not accessible");
        var button = Child<Button>(container) ?? throw new InvalidOperationException("History action not found");
        Require(button.DataContext == caption, "Stale history control");
        return button;
    }

    private static T? Child<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T found) return found;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Child<T>(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        return null;
    }

    private static async Task ShotAsync(Window window, string? directory, string name)
    {
        await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
        if (directory != null) await Program.ScreenshotAsync(window, Path.Combine(directory, name + ".png"));
    }
}
