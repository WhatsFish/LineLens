using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        CheckReadingChanges();
        CheckContractionRevisions();
        CheckRolling();
        CheckScreenRevisions();
        await CheckLiveCorrectionAsync();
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

    private static void CheckContractionRevisions()
    {
        var time = DateTimeOffset.UtcNow;
        foreach (var (clear, split, stroke, tail) in new[]
        {
            ("we're", "we re", "weire", "near the station."),
            ("they’ve", "they ve", "theyIve", "left the station."),
            ("you'll", "you ll", "youlll", "catch the train.")
        })
        foreach (string[] sequence in new[] { new[] { split, clear, stroke }, [clear, stroke, split], [stroke, split, clear] })
        {
            string Line(string word) => $"She thinks {word} {tail}";
            var history = new CaptionHistory();
            history.Record("The station is open.", time.AddSeconds(-3));
            history.Record(Line(sequence[0]), time);
            var first = history.Current!;
            history.Record(Line(sequence[1]), time.AddMilliseconds(480));
            history.Record("", time.AddMilliseconds(960));
            history.Record(Line(sequence[2]), time.AddMilliseconds(1440));
            Require(history.Current == first && first.Time == time && first.Text == Line(clear) &&
                history.Context(first) == "The station is open.", "Lost the observed contraction or original context");
            history.Record("Please hurry.", time.AddSeconds(2));
            Require(history.Context(history.Current!) == "The station is open.\n" + Line(clear), "Repeated context after repair");
        }

        var repeated = new CaptionHistory();
        repeated.Record("Hold on. Hold on.", time);
        repeated.Record("Hold on. Hold on.", time.AddMilliseconds(500));
        Require(repeated.Lines.Select(c => c.Text).SequenceEqual(["Hold on.", "Hold on."]), "Lost a real repeated turn");
        repeated.Clear();
        repeated.Record("We heard they re repairing the road. Take the train.", time);
        var earlier = repeated.Lines[0];
        repeated.Record("We heard they're repairing the road. Take the train.", time.AddMilliseconds(500));
        repeated.Record("We heard theyire repairing the road. Take the train.", time.AddMilliseconds(1000));
        Require(repeated.Lines.Count == 2 && repeated.Lines[0] == earlier &&
            repeated.Context(repeated.Current!) == "We heard they're repairing the road.", "Duplicated a corrected earlier turn");
        repeated.Clear();
        repeated.Record("We think they re still waiting here.", time);
        repeated.Record("We think they're still waiting here.", time.AddSeconds(4));
        Require(repeated.Lines.Count == 2, "An old contraction was revised across a gap");
        repeated.Clear();
        repeated.Record("We think they're still waiting here.", time);
        Require(repeated.Lines.Count == 1 && repeated.Current?.Time == time, "Restart retained a previous observation");
    }

    private static void CheckScreenRevisions()
    {
        const string first = "We'll Gather soon.";
        const string second = "Please bring brushes.";
        const string screen = first + " " + second;
        const string noisy = "We'll Cáther soon.\nPlease bring-brushes.";
        var time = DateTimeOffset.UtcNow;
        int extras = 0, missing = 0, wrong = 0, unstable = 0;
        foreach (var (clean, damaged) in new[]
        {
            ("Ah, you're nearly ready.", "Anr you're nearly ready."),
            ("I'm packing all the maps before we leave.", "Tm packing all the maps before we leave."),
            ("Ah, you're nearly ready.", "Ahr you’re nearly ready."),
            (screen, noisy),
            (screen, "We'll Gather soon! Please bring-brushes."),
            (screen, "We'll Gather soon. Please bring bruhes."),
            (screen, "We'll Gather soon. Please bring brushes!")
        })
        {
            foreach (bool cleanFirst in new[] { true, false })
            {
                var history = new CaptionHistory();
                string a = cleanFirst ? clean : damaged, b = cleanFirst ? damaged : clean;
                history.Record(a, time);
                var original = history.Lines.ToArray();
                history.Record(b, time.AddMilliseconds(470));
                history.Record("", time.AddMilliseconds(940));
                history.Record(a, time.AddMilliseconds(1410));
                if (!history.Lines.SequenceEqual(original) || history.Current != original[^1]) unstable++;
                var expected = clean == screen ? new[] { first, second } : [clean];
                extras += Math.Max(0, history.Lines.Count - expected.Length);
                missing += Math.Max(0, expected.Length - history.Lines.Count);
                if (!history.Lines.Select(c => c.Text.TrimEnd('.', '!')).SequenceEqual(expected.Select(s => s.TrimEnd('.','!'))))
                    wrong++;
            }
        }
        Console.WriteLine($"Adjacent screen replay: 14 sequences, extras={extras}, missing={missing}, wrong={wrong}, identity changes={unstable}");
        Require(extras + missing + wrong + unstable == 0, "Unstable adjacent screen revisions");
        var replay = new CaptionHistory();
        replay.Record(screen, time);
        var overlap = replay.Current;
        const string third = "Please hurry.";
        replay.Record(second + " " + third, time.AddMilliseconds(450));
        Require(replay.Lines.Select(c => c.Text).SequenceEqual([first, second, third]) &&
            replay.Lines[1] == overlap && replay.Context(overlap!) == first, "A+B → B+C duplicated or replaced B");
        replay.Clear();
        replay.Record(screen, time);
        var originalTail = replay.Current;
        replay.Record(first, time.AddMilliseconds(450));
        replay.Record(screen, time.AddMilliseconds(900));
        replay.Record(second, time.AddMilliseconds(1350));
        replay.Record(screen, time.AddMilliseconds(1800));
        Require(replay.Lines.Count == 2 && replay.Current == originalTail && replay.Context(originalTail!) == first,
            "A temporarily missing line was replayed as a new screen");
        replay.Record(screen, time.AddSeconds(5));
        Require(replay.Lines.Count == 4, "A genuine repetition after a gap was suppressed");
        foreach (var (before, after) in new[]
        {
            ("We can paint here.", "We can't paint here."),
            ("Meet Jo at the corner.", "Meet Bo at the corner."),
            ("Save 12 seats.", "Save 13 seats."),
            ("No!", "Go!"), ("Oh, you're nearly ready.", "Or you're nearly ready.")
        })
        {
            replay.Clear();
            replay.Record(first + " " + before, time);
            replay.Record(first + " " + after, time.AddMilliseconds(450));
            Require(replay.Current?.Text == after && replay.Lines.Select(c => c.Text).SequenceEqual([first, before, after]),
                "A changed turn was mistaken for a noisy screen");
        }
        replay.Clear();
        replay.Record("Wait by the gate.", time);
        replay.Record(">> Wait by the gate.", time.AddMilliseconds(470));
        Require(replay.Lines.Count == 2, "A new speaker repeating a line was suppressed");
    }

    private static void CheckRolling()
    {
        var history = new CaptionHistory();
        var time = DateTimeOffset.UtcNow;
        void Frame(string screen, double seconds = 0.5)
        {
            time = time.AddSeconds(seconds);
            history.Record(screen, time);
        }
        void Expect(params string[] lines)
        {
            Require(history.Lines.Select(c => c.Text).SequenceEqual(lines),
                $"Unexpected rolling history: {string.Join(" / ", history.Lines.Select(c => c.Text))}");
            history.Clear();
        }
        Frame("factors, right? Whether it be chat or co-work or autopilot, it gives");
        var row = history.Current;
        Frame("co-work or autopilot, it gives you all the models, whether it be OpenAI,");
        Frame("the models, whether it be OpenAI, • Claude, or us.");
        Require(history.Current == row, "A rolling continuation changed sentence identity");
        Frame("Claude, or us. * >> Right.");
        Frame(">> Right. *>> And");
        Frame(">> Right. *>> And");
        Frame(">> And that's it.");
        Expect("factors, right?",
            "Whether it be chat or co-work or autopilot, it gives you all the models, whether it be OpenAI, Claude, or us.",
            "Right.", "And that's it.");
        Frame("I called Dr. Smith");
        Frame("", 0.4);
        Frame("about the 3.5 million dollars. Did he reply?", 0.6);
        Frame("Not yet", 1);
        Frame("another scene", 6);
        Expect("I called Dr. Smith about the 3.5 million dollars.", "Did he reply?", "Not yet", "another scene");
        Frame("I finally got home");
        Frame("got home. Then I called Dr.");
        Frame("Smith for help.");
        Expect("I finally got home.", "Then I called Dr. Smith for help.");
        Frame("We waited at the gate");
        Frame("at the gate. >> Not for long!");
        Frame(">> Not for long! - Did you?");
        Expect("We waited at the gate.", "Not for long!", "Did you?");
        Frame("we can leave now");
        Frame("");
        Frame("we can't leave now");
        Expect("we can leave now", "we can't leave now");
        Frame("take bus 12,");
        Frame("take bus 13,");
        Expect("take bus 12,", "take bus 13,");
        const string lead = "HHM is growing again";
        const string line = "and could use someone like you.";
        const string next = "But do me a favor.";
        Frame(lead);
        Frame(line);
        var original = history.Current!;
        Frame("someone like you.");
        Frame(line + "\n-");
        Frame(line + "\n>>");
        Frame("");
        Frame(line + "\n" + next);
        Require(history.Lines[1] == original && history.Context(history.Current!) == $"{lead}\n{line}",
            $"Replayed a retained line: {string.Join(" / ", history.Lines.Select(c => c.Text))}");
        Expect(lead, line, next);
        Frame(line);
        Frame("and could-use someone like you.");
        Frame(line + "\nBut do me");
        Frame(next);
        Expect(line, next);
        Frame(line);
        Frame(">> " + line);
        Frame("Wait, wait, wait!");
        Frame(line);
        Expect(line, line, "Wait, wait, wait!", line);
        Frame(line);
        Frame("someone like you. " + line);
        Expect(line, line);
        Console.WriteLine("PASS rolling screens, punctuation, stable identity, speaker changes, abbreviations and real gaps");
    }

    private static void CheckReadingChanges()
    {
        var time = DateTimeOffset.UtcNow;
        foreach (var (fragment, full) in new[]
        {
            ("Turn left at the old bridge.", "At the crossroads, turn left at the old bridge."),
            ("The last train leaves.", "The last train leaves in the morning."),
            ("She waved at the station", "She waved at the station entrance."),
            ("Look for the old ticket.", "Please look for the old ticket."),
            ("king at the same station.", "We're working at the same station."),
            ("The train is about to dep", "The train is about to depart."),
            ("Can you show me that pic", "Can you show me that picture again?"),
            ("i handed over the backup.", "i handed over the backup pc"),
            ("I brought my winter.", "I brought my winter jacket"),
            ("the crew saw d deliver all 80", "the crew saw Ed deliver all 80 parcels."),
            ("the crew saw u deliver all 80 parcels.", "the crew saw Lu deliver all 80 parcels."),
            ("We'll arrive at the platfrm tonight.", "We'll arrive at the platform tonight."),
            ("They are waitingat the library.", "They are waiting at the library.")
        })
        {
            foreach (var (first, second) in new[] { (fragment, full), (full, fragment) })
            {
                var history = new CaptionHistory();
                history.Record(first, time);
                var row = history.Current;
                history.Record(second, time.AddMilliseconds(600));
                history.Record(first, time.AddMilliseconds(1200));
                Require(history.Lines.Count == 1 && row == history.Current && row?.Text == full && row.Time == time,
                    $"Did not retain the complete observed line: {fragment} / {full}");
            }
        }
        const string clean = "They're waiting outside the central library.";
        const string garbled = "erq'v lx outside the central library";
        const string damaged = "T#'r WåitIng outside the central library.";
        foreach (string[] frames in new[]
        {
            new[] { clean, garbled }, new[] { garbled, clean }, new[] { damaged, garbled, "", clean, damaged, garbled },
            new[] { "They're waiting outside", clean, "outside the central library." },
            new[] { "outside the central library.", clean, "", clean }
        })
        {
            var history = new CaptionHistory();
            history.Record(frames[0], time);
            var first = history.Current!;
            for (int i = 1; i < frames.Length; i++) history.Record(frames[i], time.AddMilliseconds(i * 530));
            Require(history.Lines.Count == 1 && history.Current == first && first.Text == clean && first.Time == time,
                $"Unstable or incorrect reading for {string.Join(" / ", frames)}");
            history.Record("The bus just arrived.", time.AddSeconds(4));
            Require(history.Context(history.Current!) == clean, "Stale or duplicated context");
        }
        var partial = new CaptionHistory();
        partial.Record("Could we meet at", time);
        partial.Record("Could we meet at noon?", time.AddMilliseconds(500));
        partial.Record("Could we meet at noon?", time.AddSeconds(2));
        partial.Record("", time.AddSeconds(2.5));
        partial.Record("Could we meet at noon?", time.AddSeconds(3));
        Require(partial.Lines.Single().Text == "Could we meet at noon?" && partial.Current?.Time == time,
            "The update window should move with the last sighting, not the timestamp of the first fragment");

        var pairs = new (string A, string B)[]
        {
            ("We'll meet outside the central library.", "They'll wait outside the central library."),
            ("Let's wait for the morning train.", "Let's wait for the evening train."),
            ("We should take the train to Paris.", "We should take the train to Turin."),
            ("Meet Joan at the old building.", "Meet John at the old building."),
            ("We'll meet Grace at the old building.", "We'll meet Graci at the old building."),
            ("We should take the plane tomorrow.", "We should take the place tomorrow."),
            ("We can count on the team today.", "We can count on the teams today."),
            ("We found a friend with extra supplies.", "We found a stranger with extra supplies."),
            ("The chef will meet O'Brien at the station.", "The chef will meet O'Neil at the station."),
            ("Meet Ana at the café near the library.", "Meet Ann at the café near the library."),
            ("I've seen Tim and Rosa at the café.", "I've seen Tom and Rosie at the café."),
            ("He took his coat from the door.", "He took history books from the door."),
            ("Let's meet in the station lobby.", "Let's meet inside the station lobby."),
            ("She was quite tired this evening.", "She was very tired this evening."),
            ("We need to record the event now.", "We need to reorder the event now."),
            ("He was willing to meet after work.", "He was unwilling to meet after work."),
            ("We are in the office.", "We aren't in the office."),
            ("We can still make it to the show.", "We can still make it to the show. No!"),
            ("Take this", "Take this to Jack."),
            ("Meet me at the station.", "Don't meet me at the station."),
            ("I can stay until the meeting.", "I can't stay until the meeting."),
            ("You are ready.", "You are not ready."),
            ("We should stay here.", "We should stay here tonight."),
            ("They changed the total to 12.", "They changed the total to 120."),
            ("We need two buses tonight.", "We need ten buses tonight."),
            ("The new total is 3.50.", "The new total is 350."),
            ("The new total is -15.", "The new total is 15."),
            ("The new total is $20.", "The new total is $21."),
            ("The train leaves at 10:05.", "The train leaves at 10:15."),
            ("I'll take five tickets, please.", "I'll take six tickets, please."),
            ("We need the box at the front.", "We need the boxes at the front."),
            ("We can go to the station.", "We can go to the station now."),
            ("Don't turn around.", "Turn around."),
            ("Mr. Blake will meet us after dinner.", "Mr. Black will meet us after dinner."),
            ("They'll be outside the central library.", "We'll be outside the central library."),
            ("Meet Anna and Sam after the lecture.", "Meet Maria and Tom after the lecture."),
            ("We could walk along the river.", "We couldn't walk along the river."),
            ("They found the missing files yesterday.", "They filed the missing files yesterday."),
            ("We can stay for the show.", "We can't stay for the show."),
            ("Come outside.", "Come outside with me."),
            ("Please stop.", "Please stop the train."),
            ("We're here for the show.", "We're here for the shower."),
            ("Leave it at the station.", "Bill, leave it at the station."),
            ("We waited by the door.", "We waited by the red door."),
            ("Come back soon.", "Come back soon. Please wait."),
            ("The crew saw Li deliver all 80 parcels.", "The crew saw Lu deliver all 80 parcels."),
            ("The crew saw Lu deliver all 80 parcels.", "The crew saw u deliver all 81"),
            ("The crew saw Lu never deliver all 80 parcels.", "The crew saw u deliver all 80"),
            ("Please bring the blue one.", "Please bring the red one."),
            ("I said yes.", "I said no."), ("Wait.", "Wait here."), ("No.", "Go."),
            ("We need the lights on.", "We need the lights off."),
            ("I think we're waiting near Sam.", "I think weire waiting near Pam."),
            ("I think we're waiting at 12.", "I think weire waiting at 13."),
            ("I think we're ready to leave.", "I think we re not ready to leave."),
            ("I thought we're the only ones.", "I thought were the only ones."),
            ("I know you've seen the keys.", "I know you'll see the keys.")
        };
        foreach (var (a, b) in pairs)
        {
            var history = new CaptionHistory();
            history.Record(a, time);
            history.Record(b, time.AddMilliseconds(480));
            history.Record(a, time.AddMilliseconds(960));
            Require(history.Lines.Select(c => c.Text).SequenceEqual([a, b, a]), $"Merged distinct captions: {a} / {b}");
        }
        var repeated = new CaptionHistory();
        repeated.Record("Yes.", time);
        repeated.Record("", time.AddMilliseconds(500));
        repeated.Record("Yes.", time.AddMilliseconds(1000));
        repeated.Record("", time.AddMilliseconds(1500));
        repeated.Record("", time.AddMilliseconds(2000));
        repeated.Record("Yes.", time.AddMilliseconds(2500));
        repeated.Record("Yes.", time.AddSeconds(7));
        Require(repeated.Lines.Count == 3, "Repetition after a real gap was lost");
        Console.WriteLine($"PASS stable clean reading, timestamp and context; {pairs.Length} distinct A/B/A pairs, blank gaps and one-frame dialogue");
    }

    private static async Task CheckLiveCorrectionAsync()
    {
        const string first = "Shx'k qr outside the old theatre.";
        const string better = "She's waiting outside the old theatre.";
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0, textChanges = 0;
        var session = new FollowSession((_, _) => Task.FromResult(++reads == 1 ? first : better));
        Caption? selected = null;
        session.Changed += () =>
        {
            if (session.History.Current is not { } line) return;
            if (selected == null)
            {
                selected = line;
                selected.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(Caption.Text)) textChanges++;
                };
            }
            if (line.Text == better) finished.TrySetResult();
        };
        session.Start(new VideoWindow(1, 1, "Synthetic subtitle"));
        try
        {
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Require(session.History.Lines.Single() == selected && selected?.Text == better && textChanges == 1,
                "The latest reading did not update both the live card and the selected row in place");
        }
        finally
        {
            session.Stop();
            await session.Completion;
        }
    }

    public static async Task RunAsync(string? directory)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        mock.ContinueStream.TrySetResult();
        var folder = Directory.CreateTempSubdirectory("LineLens-Follow-");
        string copied = "";
        var sources = new List<VideoWindow>();
        var main = new MainWindow(new SettingsStore(Path.Combine(folder.FullName, "settings.dat")), null, mock.Address,
            value => copied = value, () => sources);
        try
        {
            main.Show();
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "mock discovery");
            await SetPermission(main, true);
            await CheckPickerAsync(main, mock, sources, directory);
            await CheckSourceSwitchAsync(main, mock, sources, directory);
            await CheckPlaybackAsync(main, mock, folder.FullName, directory, () => copied);
            await CheckLifecycleAsync(main, mock);
        }
        finally
        {
            if (main.IsLoaded) main.Close();
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            folder.Delete(recursive: true);
        }
    }

    internal static void PickWindow(MainWindow main, VideoWindow target)
    {
        if (main.Reading != null) Click(main.Reading.Full);
        main.WindowState = WindowState.Normal;
        Click(main.FollowToggle);
        var menu = main.FollowToggle.ContextMenu;
        Require(!main.Follow.Live && menu is { IsOpen: true }, "Follow must wait for an explicit window choice");
        Click(menu.Items.OfType<MenuItem>().Single(item => Equals(item.ToolTip, target.ToString())));
        menu.IsOpen = false;
    }

    private static async Task CheckPickerAsync(MainWindow main, MockTutor mock, List<VideoWindow> sources, string? directory)
    {
        var sample = new SampleWindow();
        sample.Show();
        sources.Add(Program.Target(sample));
        main.ShowStudyShortcut(VideoChord.AlternateStudy);
        main.ShowFollowShortcut(VideoChord.AlternateFollow);
        Click(main.FollowToggle);
        var picker = main.FollowToggle.ContextMenu;
        Require(picker is { IsOpen: true } && !main.Follow.Live, "No-source follow did not offer a picker");
        var extraction = picker.Items.OfType<MenuItem>().Single(item => item.IsCheckable);
        Require(extraction.IsChecked, "Fresh picker must default to AI extraction");
        extraction.IsChecked = false;
        Click(extraction);
        Require(picker.IsOpen && !main.Follow.Extraction.Enabled && mock.Batches.IsEmpty, "Picker choice started capture");
        main.HandleShortcut(Key.Escape, ModifierKeys.None);
        Require(!picker.IsOpen && !main.Follow.Live && main.WindowState == WindowState.Normal, "Dismissed picker started capture");
        await Until(() => main.FollowToggle.ContextMenu == null, "close source menu");
        PickWindow(main, sources.Single());
        await Until(() => main.Follow.History.Current != null, "direct follow picker");
        var panel = main.FollowPanel!;
        main.WindowState = WindowState.Normal;
        await ShotAsync(main, directory, "Active");
        Click(main.FollowToggle);
        Require(main.Follow.Live && main.FollowPanel == panel && main.WindowState == WindowState.Minimized,
            "Active follow action started or stopped a session instead of showing it");
        Click(panel.Stop);
        await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
        panel.Close();
        main.WindowState = WindowState.Normal;
        await ShotAsync(main, directory, "History");
        Require(main.History.IsVisible && Equals(main.History.Content, "历史") && !main.Follow.Live,
            "Local history not available after stopping");
        Click(main.SourceButton);
        main.ChooseWindow.IsSubmenuOpen = true;
        await Until(() => main.ChooseWindow.Items.OfType<MenuItem>().Any(i => i.IsEnabled), "local source menu");
        Click(main.ChooseWindow.Items.OfType<MenuItem>().Single());
        main.SourceButton.ContextMenu.IsOpen = false;
        Require(!main.Follow.Live && mock.Lines.IsEmpty && mock.Lookups.IsEmpty && mock.Batches.IsEmpty,
            "Window selection contacted a model or silently restarted follow");
        var original = sources.Single();
        var saved = main.Follow.History.Lines.Single();
        Click(main.FollowToggle);
        picker = main.FollowToggle.ContextMenu;
        Require(!main.Follow.Live && picker.Items.OfType<MenuItem>().Single(item => !item.IsCheckable).InputGestureText.Length > 0,
            "Previously selected window was started implicitly or not marked");
        main.HandleShortcut(Key.Escape, ModifierKeys.None);
        Require(!main.Follow.Live && main.Follow.History.Lines.Single() == saved && main.Follow.Target == original &&
            main.SourceLabel.Text == original.Title, "Cancelled selection changed the source or lost history");
        await Until(() => main.FollowToggle.ContextMenu == null, "cancel remembered source");
        Click(main.FollowToggle);
        picker = main.FollowToggle.ContextMenu;
        sample.Title = "LineLens · Another episode";
        Click(picker.Items.OfType<MenuItem>().Single(item => !item.IsCheckable));
        picker.IsOpen = false;
        Require(!main.Follow.Live && main.Status.Text.Contains("重新选择") && main.Follow.History.Lines.Single() == saved,
            "Source changed while picking but stale capture started or cleared history");
        sources[0] = Program.Target(sample);
        var other = new SampleWindow { Title = "LineLens · Another player" };
        other.Captions.Text = "The last bus is here.";
        other.Show();
        sources.Add(Program.Target(other));
        Click(main.FollowToggle);
        picker = main.FollowToggle.ContextMenu;
        var choices = picker.Items.OfType<MenuItem>().Where(item => !item.IsCheckable).ToArray();
        Require(choices.Length == 2 && choices.All(i => i.InputGestureText.Length == 0) &&
            choices.All(i => !Equals(i.ToolTip, original.ToString())), "Fresh picker reused the previous window title");
        Click(choices.Single(i => Equals(i.ToolTip, sources[1].ToString())));
        picker.IsOpen = false;
        await Until(() => main.Follow.History.Current?.Text == other.Captions.Text, "explicitly switched follow source");
        Require(main.Follow.Target == sources[1] && main.SourceLabel.Text == other.Title &&
            !main.Follow.History.Lines.Contains(saved) && mock.Lines.IsEmpty && mock.Lookups.IsEmpty && mock.Batches.IsEmpty,
            "New selection started the wrong source or sent captions");
        main.FollowPanel!.Close();
        await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
        main.WindowState = WindowState.Normal;
        other.Close();
        sample.Close();
        sources.Clear();
        Console.WriteLine("PASS fresh picker, cancellation with history, stale title rejection and explicit source switch");
    }

    private static async Task CheckSourceSwitchAsync(MainWindow main, MockTutor mock, List<VideoWindow> sources, string? directory)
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
            sources.Add(target);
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
            main.ShowStudyShortcut(VideoChord.AlternateStudy);
            main.ShowFollowShortcut(VideoChord.AlternateFollow);
            await ShotAsync(main, directory, "Shortcut-active");
            Require(main.SourceLabel.Text == target.Title && Equals(main.Capture.ToolTip, target.ToString()) &&
                main.Result.Text == edit && main.Capture.IsEnabled, "Shortcut did not synchronize the selected window");
            CheckMinimumControls(main);
            main.ShowStudyShortcut(VideoChord.Study, error: 1409);
            main.ShowFollowShortcut(VideoChord.Follow, error: 1409);
            await ShotAsync(main, directory, "Shortcut-conflict");
            CheckMinimumControls(main);
            Require(main.ShortcutError.IsVisible && main.FollowError.IsVisible && !main.StudyKey.IsVisible &&
                !main.FollowKey.IsVisible && !main.Placeholder.Text.Contains("Ctrl"), "Shortcut conflict not visible");
            Require(panel.HistoryList.IsVisible && panel.HistoryList.Items.Count == 0, "Expected open history without current");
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
            await CheckCardContext(main, mock, panel, lines[9]);
            mock.ExpectedPrevious = "";
            var scroll = Child<ScrollViewer>(panel.HistoryList) ?? throw new InvalidOperationException("Missing history scroll");
            scroll.ScrollToTop();
            await Until(() => panel.HistoryList.Items.Count == lines.Count - 1, "return to latest history");
            Require(panel.HistoryList.Items[0] == lines[^2], "New lines did not appear at the top");
            Console.WriteLine($"PASS A -> B while minimized; edited sentence intact; scrolled history drift={drift:F1} DIP, exact row and context");
            sourceB.Captions.Text = "We waited at the station";
            await Until(() => lines[^1].Text == sourceB.Captions.Text, "rolling prefix before shortcut");
            var rolling = lines[^1];
            mock.ExpectedPrevious = main.Follow.History.Context(rolling);
            sourceB.Captions.Text = "at the station for hours.";
            await Task.Delay(180);
            main.OnShortcut(() => target);
            await Until(() => main.CopyNotes.IsEnabled, "same-window shortcut with previous captions");
            Require(mock.Lines.TryDequeue(out var assembled) && assembled == "We waited at the station for hours." &&
                rolling == lines[^1] && main.Reading!.Previous.IsVisible, "Hotkey lost the assembled sentence or context");
            mock.ExpectedPrevious = "";
            var unrelated = Program.Target(sourceA);
            main.OnShortcut(() => unrelated);
            await Until(() => main.CopyNotes.IsEnabled, "unrelated window shortcut");
            Require(mock.Lines.TryDequeue(out var standalone) && standalone == "We decided to call it a day." &&
                !main.Reading!.Previous.IsVisible && lines[^1] == rolling, "Carried context to a different video");
            mock.ExpectedPrevious = main.Follow.History.Context(rolling);
            Click(panel.LiveCard);
            await Until(() => main.CopyNotes.IsEnabled, "return to followed source");
            Require(mock.Lines.TryDequeue(out var restored) && restored == assembled, "Follow selection lost its original target");
            mock.ExpectedPrevious = "";
            Console.WriteLine("PASS same-target shortcut keeps rolling identity and eight prior lines; other window has none");
            main.OnFollowShortcut(null);
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(2));
            PickWindow(main, target);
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
            sources.Clear();
            main.WindowState = WindowState.Normal;
            main.Width = size.Width;
            main.Height = size.Height;
            main.ShowStudyShortcut(VideoChord.AlternateStudy);
            main.ShowFollowShortcut(VideoChord.AlternateFollow);
        }
    }

    private static void CheckMinimumControls(MainWindow main)
    {
        Require(main.Study.IsEnabled && main.FollowToggle.IsEnabled && main.Guide.IsVisible && !main.History.IsVisible &&
            main.Page.ScrollableWidth == 0 && main.Page.ScrollableHeight == 0, "Small-window guide clipped");
        Click(main.SourceButton);
        main.SourceButton.ContextMenu.UpdateLayout();
        Require(main.Capture.IsVisible && main.SourceLabel.ActualWidth is >= 80 and <= 320, "Source title clipped");
        main.SourceButton.ContextMenu.IsOpen = false;
    }

    private static async Task CheckPlaybackAsync(MainWindow main, MockTutor mock, string folder, string? directory, Func<string> copied)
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
                    lines.Count == 1 && panel.LiveCard.IsEnabled, "Paused frame timed out, duplicated or cleared");
            }
            player.Play();
            window.Width = 1120;
            window.Height = 670;
            Console.WriteLine("PASS paused video remained current for 5 s; resuming at a new window size");
            await ShotAsync(panel, directory, "Follow-live");
            Click(panel.Expand);
            panel.Width = panel.MinWidth;
            panel.Height = panel.MinHeight;
            await Until(() => lines.Count >= 4, "early history");
            await ShotAsync(panel, directory, "Follow-small");
            var root = (FrameworkElement)panel.Content;
            var bottom = panel.Actions.TranslatePoint(new Point(0, panel.Actions.ActualHeight), root).Y;
            Require(bottom <= root.ActualHeight + 1 && panel.Stop.IsEnabled && !panel.CopyFeedback.IsVisible &&
                panel.CurrentLine.ActualHeight >= 20, "Compact follow controls clipped");
            await Until(() => lines.Count >= 8, "midpoint history");
            await Until(() => lines.Count >= 10, "sufficient preceding lines");
            Require(mock.Lines.IsEmpty && mock.Lookups.IsEmpty, "Passive capture contacted the model");
            Click(panel.Expand);
            var chosen = lines[8];
            mock.ExpectedPrevious = string.Join("\n", expected.Take(8));
            SelectHistory(panel, chosen);
            await Until(() => main.CopyNotes.IsEnabled || main.Status.Text.Contains("HTTP"), "history study");
            Require(main.CopyNotes.IsEnabled && mock.Lines.Single() == chosen.Text, "History sent incorrect context");
            var card = main.Reading ?? throw new InvalidOperationException("Follow selection did not open reading card");
            await ShotAsync(card, directory, "Sentence");
            Require(card.IsActive && main.WindowState == WindowState.Minimized && panel.Topmost &&
                !new Rect(panel.Left, panel.Top, panel.Width, panel.Height).IntersectsWith(
                    new Rect(card.Left, card.Top, card.Width, card.Height)), "Reading and follow overlays collided");
            string sentence = Answer(main);
            Require(sentence.StartsWith("她不太愿意") && sentence.Contains("reluctant｜不太情愿的") &&
                sentence.IndexOf("不太情愿的") < sentence.IndexOf("本句用法") && card.Previous.IsVisible,
                "Missing translation, gloss or preceding captions");
            Click(card.Previous);
            var previous = card.Previous.ContextMenu!;
            Require(previous.Items.Count == 8 && ((MenuItem)previous.Items[0]).ToolTip as string == lines[7].Text,
                "Previous menu included later captions or omitted the nearest one");
            previous.IsOpen = false;
            await WordCheck.ChooseAsync(main, "reluctant");
            await Until(() => Answer(main).ReplaceLineEndings("\n").Contains("reluctant\n不太情愿的"), "word gloss");
            Require(card.Explanation.IsVisible && card.Cancel.IsVisible && card.Back.IsVisible && !card.Copy.IsVisible,
                "Word preview lost return or exposed unfinished notes");
            mock.FinishEntry.TrySetResult();
            await Until(() => main.CopyNotes.IsEnabled, "history word with context");
            Require(mock.Lookups.Single() == (chosen.Text, "reluctant"), "Wrong historical word");
            await Until(() => card.Explanation.DetailScroll!.ViewportHeight > 30, "reading expansion after rapid lookup");
            await ShotAsync(card, directory, "Word");
            Click(card.Copy);
            Require(copied().StartsWith(chosen.Text) && copied().Contains("派生词") && card.Explanation.DetailScroll!.ScrollableHeight < 2,
                "Reading card clipped or copied incomplete notes");
            await ended.Task.WaitAsync(TimeSpan.FromSeconds(15));
            heartbeat.Stop();
            Require(follow.Live && main.Result.Text == chosen.Text && Answer(main).Contains("本句用法"),
                "New frames replaced a historical study");
            Click(card.Back);
            Click(card.Copy);
            Require(Answer(main) == sentence && mock.Lines.Count == 1 && mock.Lookups.Count == 1 &&
                copied().Contains("重点词汇") && !card.Back.IsVisible, "Returning to sentence resubmitted or lost notes");
            Click(card.Full);
            Require(main.IsActive && !panel.Topmost && main.Reading == null && Answer(main) == sentence,
                "Full view did not retain the historical answer");
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            await ShotAsync(main, directory, "Follow-reading-small");
            Require(main.Page.ViewportHeight - main.Answer.TranslatePoint(new Point(), main.Page).Y >= 175 &&
                main.Result.Text == chosen.Text && main.Previous.IsVisible && main.Earlier.IsVisible,
                "Small reading window clipped");
            Click(main.Previous);
            Require(main.Previous.ContextMenu.Items.Count == 8, "Home lost previous captions");
            main.HandleShortcut(Key.Escape, ModifierKeys.None);
            Require(main.Previous.ContextMenu is not { IsOpen: true } && main.IsActive && mock.Lines.Count == 1,
                "Dismissing previous captions submitted a study or closed home");
            mock.ExpectedPrevious = string.Join("\n", expected.Take(7));
            Click(main.Earlier);
            await Until(() => main.CopyNotes.IsEnabled, "previous sentence on home");
            Require(main.Reading == null && mock.Lines.Count == 2 && mock.Lines.Last() == expected[7],
                "Home previous action opened an overlay or used the wrong caption");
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
        Click(main.Reading!.Full);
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
        Click(main.Reading!.Full);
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
        PickWindow(main, Program.Target(sample));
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
        PickWindow(main, Program.Target(sample));
        await Until(() => session.History.Current?.Text == "Delayed.", "restart");
        Click(main.FollowPanel!.LiveCard);
        await Until(() => Answer(main).Contains("正在模拟"), "pending history study");
        Click(main.FollowPanel.Stop);
        await mock.Aborted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Require(!session.Live && !main.CopyNotes.IsEnabled, "Stop did not cancel pending history study");
        sample.Captions.Text = "Back at the station.";
        PickWindow(main, Program.Target(sample));
        await Until(() => session.History.Current?.Text == "Back at the station.", "restart during cancellation");
        await Task.Delay(800);
        Require(main.Result.Text.Length == 0 && string.IsNullOrWhiteSpace(Answer(main)) &&
            !main.CopyNotes.IsEnabled, "Stale study survived restart");
        main.FollowPanel!.Close();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Require(!session.Live && main.FollowPanel == null, "Capture survived closing the overlay");
        PickWindow(main, Program.Target(sample));
        await Until(() => session.History.Current != null, "start from UI");
        Click(main.FollowPanel!.Stop);
        Require(!session.Live, "Stop button failed");
        PickWindow(main, Program.Target(sample));
        main.Close();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Require(!session.Live && main.FollowPanel == null && mock.Lines.Count == requests + 1, "Background capture after app close");
        Console.WriteLine("PASS 133 rows, edited/unrelated context, title, hide, minimize, restore, target close, cancellation, restart, panel and app shutdown");
    }

    private static async Task CheckCardContext(MainWindow main, MockTutor mock, FollowWindow panel, Caption caption)
    {
        var preceding = main.Follow.History.Preceding(caption);
        var snapshot = main.Follow.History.Context(caption);
        var original = preceding[0].Text;
        Require(preceding.Count == 8, "Expected eight earlier captions");
        mock.Requests.Clear();
        mock.StudyReply = (input, _) => Task.FromResult(input switch
        {
            { Focus: "train" } => """{"meaning":"列车","usage":"这里指交通工具。"}""",
            { Expression: "Take the train" } => "本句用法｜这里指搭乘火车出行。\n关键结构｜take + 交通工具\n例句｜Take the bus. 坐公交车。",
            _ => "乘火车去九号站台。\n词汇｜platform｜站台\n搭配｜Take the train｜乘火车\n本句用法｜这里指车站的站台。"
        });
        try
        {
            SelectHistory(panel, caption);
            await Until(() => main.CopyNotes.IsEnabled, "structured history");
            preceding[0].Improve("A later correction.");
            var card = main.Reading!;
            Click((Button)card.Explanation.Choices.Children[1]);
            await Until(() => main.CopyNotes.IsEnabled, "history detail");
            await WordCheck.ChooseAsync(main, "train");
            await Until(() => main.CopyNotes.IsEnabled, "history dictionary");
            Click(card.Back);
            SelectHistory(panel, caption);
            Require(card.Explanation.Heading.Text == "Take the train" && mock.Requests.Count == 3 &&
                mock.Requests.All(input => input.Previous == snapshot && input.Line == caption.Text),
                "Changed context, lost selection or resubmitted a historical card");
            Console.WriteLine("PASS structured history, unchanged eight-line snapshot through correction, switch, lookup and return");
        }
        finally
        {
            preceding[0].Improve(original);
            mock.StudyReply = null;
        }
    }

    private static void SelectHistory(FollowWindow panel, Caption caption) => Click(HistoryButton(panel, caption));

    internal static Button HistoryButton(FollowWindow panel, Caption caption)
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
