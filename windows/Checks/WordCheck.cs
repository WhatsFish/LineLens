using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using LineLens;
using static StudyCheck;

internal static class WordCheck
{
    public static void CheckRules()
    {
        var words = WordLookup.Candidates("She's reluctant, but he isn't. Reluctant? We're well-read. Rock’s, rock's!");
        Require(words.SequenceEqual(["reluctant", "well-read", "Rock’s"]), "Candidate filtering and first spelling");
        Require(!WordLookup.Candidates("It’s just me and you!").Any(), "Common word filtering");
        const string mixed = "3D and D";
        var standalone = new WordLookup.Target("D", mixed.LastIndexOf('D'));
        Require(WordLookup.Menu(mixed).Single() == standalone &&
            WordLookup.Hits(mixed, new("短语", mixed, "示例")).Single(h => h.Target.Word == "D").Target == standalone &&
            !WordLookup.Candidates("We watched a 3D movie.").Contains("D") &&
            !WordLookup.Tokens("A1 2B 字C D字").Any(), "Lookup exposed a partial alphanumeric token");
        const string line = "They took Ben for granted.";
        var phrase = StudyTopic.Ground(line, "短语", "take someone for granted", "想当然")!;
        var hits = WordLookup.Hits(line, phrase).ToArray();
        Require(phrase.Label == "take someone for granted" && hits.Select(h => h.Target.Word).SequenceEqual(["took", "for", "granted"])
            && hits[0].Length == 4 && hits[1].Start == 13 && WordLookup.Hits(line).Any(h => h.Target.Word == "Ben"),
            "A generated placeholder or inflected head lost its original position");
        Require(WordLookup.Hits("A cup of tea.").Any(h => h.Target.Word == "of") &&
            !WordLookup.Candidates("A cup of tea.").Contains("of"), "Direct and filtered targets mixed");

        const string entry = """{"meaning":"难以\u7f6e信","form":"adj.","usage":"Here \"unlikely\" means improbable."}""";
        string? previous = null;
        for (int end = 1; end < entry.Length; end++)
        {
            var part = WordLookup.Render(entry[..end], "unlikely", final: false);
            if (part == null) continue;
            Require(part.StartsWith("unlikely\n难以置信") && !part.Contains('{') && !part.Contains('\\') &&
                (previous == null || part.StartsWith(previous)), "A partial property or escape was shown");
            previous = part;
        }
        Require(previous != null && previous.Contains("\"unlikely\""), "Escaped text did not render");
        Require(WordLookup.Render($"```json\n{entry}\n```", "unlikely", final: true) == previous, "Final entry mismatch");
        foreach (var invalid in new[] { "not JSON", """{"meaning":"短"}""", """{"usage":"only"}""",
            """{"meaning":"短","usage":{}}""", """{"meaning":"短","usage":"a","usage":"b"}""", entry[..^1] })
        {
            try { WordLookup.Render(invalid, "unlikely", final: true); }
            catch (StudyException) { continue; }
            throw new InvalidOperationException("Invalid word entry accepted");
        }
        Console.WriteLine("PASS contextual candidates, every split in a structured entry, invalid response rejection");
    }

    public static async Task RunAsync(string? screenshotDirectory)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), $"LineLens-{Guid.NewGuid():N}.dat"));
        string copied = "";
        bool rejectCopy = false;
        var main = new MainWindow(store, null, mock.Address, value =>
        {
            if (rejectCopy) throw new ExternalException();
            copied = value;
        });
        try
        {
            main.Show();
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "mock discovery");
            await SetPermission(main, true);
            Click(main.Sample);
            var sample = Application.Current.Windows.OfType<SampleWindow>().Single();
            await Task.Delay(400);
            Click(main.Capture);
            await Until(() => main.Lookup.IsEnabled, "sample caption");
            Require(main.Result.Text == "We decided to call it a day." && mock.Lines.IsEmpty && mock.Lookups.IsEmpty,
                "Sample OCR must remain local");
            main.Result.Select(0, "We decided".Length);
            main.Result.SelectedText = "She was reluctant";
            const string corrected = "She was reluctant to call it a day.";
            Require(main.Result.Text == corrected && !main.CopyNotes.IsEnabled, "Edited sentence");
            Click(main.Lookup);
            Require(main.Lookup.ContextMenu!.Items.Cast<MenuItem>().Select(i => i.Header).SequenceEqual(["reluctant", "call", "day"]),
                "Menu did not follow edits");
            main.HandleShortcut(Key.Escape, ModifierKeys.None);
            Require(main.WindowState == WindowState.Normal && mock.Lookups.IsEmpty, "Dismissed menu must not submit");

            Require(!main.HandleShortcut(Key.D, ModifierKeys.Control) && !main.HandleShortcut(Key.Enter, ModifierKeys.Control) &&
                main.Lookup.ContextMenu is not { IsOpen: true } && mock.Requests.IsEmpty, "Removed shortcuts submitted a study");
            await ChooseAsync(main, "reluctant");
            await Until(() => Answer(main).Contains("不太情愿的"), "partial definition");
            Require(main.Stop.IsVisible && !main.CopyNotes.IsEnabled && !Answer(main).Contains('{')
                && !Answer(main).Contains("meaning") && mock.Lookups.Single() == (corrected, "reluctant"),
                "Stream or context was not isolated");
            mock.FinishEntry.TrySetResult();
            await Until(() => main.CopyNotes.IsEnabled, "complete entry");
            Require(Answer(main).Contains("本句用法") && main.Answer.Pages.Children.Count == 3, "Incomplete structured entry");
            Click((Button)main.Answer.Pages.Children[1]);
            Require(Answer(main).Contains("派生词"), "Missing word family");
            Click((Button)main.Answer.Pages.Children[2]);
            Require(Answer(main).Contains("例句"), "Missing example");
            Click((Button)main.Answer.Pages.Children[0]);
            await CheckReadingPaneAsync(main, screenshotDirectory, "Word-study");
            Require(!main.HandleShortcut(Key.C, ModifierKeys.Control | ModifierKeys.Shift) && copied.Length == 0 &&
                !main.HandleShortcut(Key.C, ModifierKeys.Control), "Application intercepted a copy shortcut");
            Click(main.CopyNotes);
            Require(copied.StartsWith(corrected + "\n\nreluctant\n不太情愿的") && copied.Contains("派生词")
                && !copied.Contains('{'), "Copy did not include the full finished entry");
            rejectCopy = true;
            Click(main.CopyNotes);
            Require(main.Status.Text.Contains("剪贴板") && main.CopyNotes.IsEnabled, "Clipboard failure not recoverable");
            rejectCopy = false;
            Console.WriteLine("PASS WPF sample OCR, edit, word menu, partial/final entry and in-memory copy/retry");

            main.Result.Text = "After another rehearsal, she was reluctant to call it a day, even after the last train had left the station and everyone else had packed up their equipment and gone home.";
            Require(!main.CopyNotes.IsEnabled && string.IsNullOrWhiteSpace(Answer(main)), "Stale notes after edits");
            await ChooseAsync(main, "reluctant");
            await Until(() => main.CopyNotes.IsEnabled, "long entry");
            Require(mock.Lookups.Last() == (main.Result.Text, "reluctant"), "Noninitial candidate lost context");
            await CheckReadingPaneAsync(main, null, "Long sentence");
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            await CheckReadingPaneAsync(main, screenshotDirectory, "Word-study-narrow");
            main.Result.Text = "She was uncertain.";
            await ChooseAsync(main, "uncertain");
            await Until(() => main.Status.Text.Contains("缺少"), "invalid word entry");
            Require(!main.CopyNotes.IsEnabled && main.Lookup.IsEnabled && string.IsNullOrWhiteSpace(Answer(main)),
                "Invalid entry leaked into the UI");
            main.Result.Text = "She felt hesitant.";
            await ChooseAsync(main, "hesitant");
            await Until(() => Answer(main).Contains("不太情愿的"), "cancellable entry");
            Click(main.Stop);
            Require(!main.Result.IsReadOnly && string.IsNullOrWhiteSpace(Answer(main)), "Cancel did not clear preview");
            main.Result.Text = "Let's try again.";
            Click(main.Study);
            await Until(() => main.CopyNotes.IsEnabled, "sentence after cancellation");
            await mock.Aborted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(800);
            Click(main.CopyNotes);
            Require(copied == "Let's try again.\n\n模拟译文：Let's try again.", "Late word replaced the sentence");
            main.Result.Text = "It's just me.";
            Require(!main.Lookup.IsEnabled && main.Study.IsEnabled && !main.CopyNotes.IsEnabled, "Common-word line");
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0, Key.Escape)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            main.Result.RaiseEvent(key);
            var source = new WindowInteropHelper(sample).Handle;
            await Until(() => key.Handled && main.WindowState == WindowState.Minimized &&
                VideoWindow.GetForegroundWindow() == source, "Esc back to owned sample");
            var custom = new ModelSettings { Provider = Provider.Custom, Key = mock.Key, Address = mock.Address,
                Chat = true, Model = "local-mock", AllowText = true };
            string result = await Tutor.ExplainAsync(custom, corrected, default, focus: "reluctant");
            Require(result.Contains("本句用法") && !result.Contains('{'), "Chat lookup returned raw JSON");
            Console.WriteLine("PASS invalid entry, cancel/new request, sentence notes, Esc back to sample and mock Chat");
        }
        finally { main.Close(); store.Save(null); }
    }

    internal static async Task ChooseAsync(MainWindow main, string word)
    {
        if (main.Reading is { } panel)
        {
            Click(panel.More);
            Require(panel.Lookup.IsEnabled && panel.Lookup.InputGestureText.Length == 0, "Unexpected lookup menu");
            panel.More.ContextMenu.IsOpen = false;
            Click(panel.Lookup);
            await Until(() => main.Lookup.ContextMenu is { IsOpen: true }, "lookup from overflow");
        }
        else Click(main.Lookup);
        var menu = main.Lookup.ContextMenu ?? throw new InvalidOperationException("Lookup menu missing");
        var item = menu.Items.Cast<MenuItem>().Single(i => Equals(i.Header, word));
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    private static async Task CheckReadingPaneAsync(MainWindow main, string? directory, string name)
    {
        await main.Dispatcher.InvokeAsync(main.UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var page = main.Page;
        double readingHeight = page.ViewportHeight - main.Answer.TranslatePoint(new Point(), page).Y;
        Console.WriteLine($"{name}: {main.ActualWidth}x{main.ActualHeight}, reading height {readingHeight:F0}, page height {page.ExtentHeight:F0}");
        if (directory != null) await Program.ScreenshotAsync(main, Path.Combine(directory, name + ".png"));
        Require(readingHeight >= 175 && page.ScrollableWidth == 0 && main.Answer.DetailScroll == null,
            "Reading pane clipped or too short");
        foreach (var button in new[] { main.Lookup, main.Study, main.CopyNotes, main.SourceButton })
        {
            var pos = button.TranslatePoint(new Point(), main);
            Require(button.IsVisible && button.IsEnabled && pos.X >= 0 && pos.X + button.ActualWidth <= main.ActualWidth,
                $"Control clipped: {button.Name}");
        }
        page.ScrollToBottom();
        await main.Dispatcher.InvokeAsync(main.UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Require(main.Answer.TranslatePoint(new Point(0, main.Answer.ActualHeight), page).Y <= page.ViewportHeight + 2 &&
            page.VerticalOffset >= page.ScrollableHeight - 2, "Last section unreachable");
        if (page.ScrollableHeight > 0)
        {
            var host = main.Answer.Sections.Children.OfType<TextBox>().Last();
            host.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = Mouse.MouseWheelEvent });
            await main.Dispatcher.InvokeAsync(main.UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(page.VerticalOffset < page.ScrollableHeight, "The answer swallowed the page scroll");
        }
        page.ScrollToTop();
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
