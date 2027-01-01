using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using LineLens;
using static StudyCheck;

internal static class NotebookUiCheck
{
    public static async Task RunAsync(string? directory)
    {
        var folder = Directory.CreateTempSubdirectory("LineLens-book-ui-");
        await using var mock = new MockTutor();
        await mock.StartAsync();
        const string source = "We started digging into regulations.";
        const string brief = "我们开始研究法规。\n短语｜digging into｜深入研究\n";
        const string complete = brief + "本句用法｜**digging into** 表示仔细查阅法规。\n关键结构｜`dig into` + 话题\n例句｜Let's dig into this. 我们深入看看。";
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        mock.StudyChunks = [brief];
        mock.StudyReply = (_, _) => release.Task;
        var main = new MainWindow(new SettingsStore(Path.Combine(folder.FullName, "test.dat")), null,
            mock.Address, _ => throw new InvalidOperationException("Unexpected copy"), () => [], folder.FullName);
        async Task Shot(Window window, string name)
        {
            await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            if (directory != null) await Program.ScreenshotAsync(window, Path.Combine(directory, name + ".png"));
        }
        try
        {
            main.Show();
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "mock ready");
            await SetPermission(main, true);
            main.Result.Text = source;
            Click(main.Study);
            await Until(() => main.Answer.Star.IsVisible, "draft");
            var watch = Stopwatch.StartNew();
            Click(main.Answer.Star);
            await Until(() => main.Book.Entries.Count == 1, "draft saved");
            Require(main.Book.Entries.Single() is { Pending: true, Expression: "dig into" }, "Wrong pending draft");
            Console.WriteLine($"Star dispatch through first observed persisted UI state {watch.Elapsed.TotalMilliseconds:F1} ms");
            release.SetResult(complete);
            await Until(() => main.CopyNotes.IsEnabled && !main.Book.Entries.Single().Pending, "complete draft");
            Require(main.Book.Entries.Single().Sections.Count == 3 && mock.Requests.Count == 1 &&
                main.Answer.Sections.Children.OfType<RichTextBox>().Any(), "Unnecessary request or missing Markdown");
            var mixed = StudyMarkup.Text("中文**’ve put**词形  *second*\n`**literal**`");
            Require(new TextRange(mixed.Document.ContentStart, mixed.Document.ContentEnd).Text.ReplaceLineEndings("\n").TrimEnd()
                == "中文’ve put词形  second\n**literal**" && mixed.Document.Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>()
                    .Any(r => r.FontWeight == FontWeights.Bold && r.Text == "’ve put"), "Inline Markdown");
            await Shot(main, "Starred");
            mock.StudyChunks = [];
            mock.StudyReply = (_, _) => Task.FromResult("""{"meaning":"法规","usage":"指适用的规定。"}""");
            await WordCheck.ChooseAsync(main, "regulations");
            await Until(() => main.CopyNotes.IsEnabled, "word");
            Click(main.Answer.Star);
            await Until(() => main.Book.Entries.Count == 2, "word saved");
            Click(main.Back);
            Click((Button)main.Answer.Choices.Children[1]);
            Require(Equals(main.Answer.Star.Content, "★") && mock.Requests.Count == 2, "Supplement lost dictionary star");
            var cacheTimes = new List<double>();
            for (int i = 0; i < 20; i++)
            {
                watch.Restart();
                Click((Button)main.Answer.Choices.Children[i % 2]);
                main.UpdateLayout();
                cacheTimes.Add(watch.Elapsed.TotalMilliseconds);
            }
            cacheTimes.Sort();
            Console.WriteLine($"20 cached WPF switches through layout: median={(cacheTimes[9] + cacheTimes[10]) / 2:F2} ms p90={cacheTimes[17]:F2} ms");
            Click(main.OpenBook);
            var window = main.OwnedWindows.OfType<NotebookWindow>().Single();
            var voices = LearningUiCheck.Descendants(main.Answer.WordVoices).OfType<Button>().ToArray();
            Require(voices.Length == 2, "Missing accent controls");
            foreach (var (language, button) in new[] { ("en-GB", voices[0]), ("en-US", voices[1]) })
            {
                var voice = Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language == language);
                Require(button.IsEnabled == (voice != null), "Missing voice should not play another accent");
                if (voice == null) continue;
                using var audio = await Pronunciation.Synthesize("call it a day", voice, default);
                Require(audio.Length > 44 && audio.ReadByte() == 'R', "Missing local speech stream");
                Console.WriteLine($"PASS {language} local synthesis in memory, no speaker output");
            }
            window.Items.SelectedIndex = 1;
            await Shot(window, "Notebook");
            Require(LearningUiCheck.Descendants(window.Preview).OfType<Pronunciation>().Single().Children.Count == 1,
                "Missing phrase pronunciation in notebook");
            Click(window.Back);
            Require(window.Items.IsVisible && !window.Detail.IsVisible, "Did not return to notebook list");
            Click(window.Select);
            window.Items.SelectAll();
            Require(window.Items.SelectedItems.Count == 2 && window.Delete.IsEnabled && !window.Detail.IsVisible,
                "Bulk selection opened detail or lost a row");
            Click(window.Select);
            Require(window.Items.SelectedItems.Count == 0 && !window.Bulk.IsVisible, "Selection leaked into normal browsing");
            var connection = new MaiMemoWindow(main.Memo) { Owner = window };
            connection.Show();
            Require(!main.Memo.Connected && connection.Panel.Automatic.IsChecked == true &&
                connection.Panel.Login.IsVisible && !connection.Panel.Commands.IsVisible && !connection.Panel.Connect.IsEnabled,
                "Unexpected new connection state");
            await Shot(connection, "Connection");
            connection.Close();
            window.Query.Text = "法规";
            window.Kind.SelectedItem = "短语";
            Require(window.Items.Items.Count == 1, "Filter mismatch");
            window.Items.SelectedIndex = 0;
            Click(window.Edit);
            window.Note.Text = "也可以用来表示仔细调查。";
            Click(window.Edit);
            await Until(() => main.Book.Entries.Any(e => e.Note.Length > 0), "note saved");
            window.Close();
            Require(mock.Requests.Count == 2, "Offline actions submitted a request");
            var reopened = new Notebook(Path.Combine(folder.FullName, "Notebook.sqlite"));
            await reopened.InitializeAsync();
            Require(reopened.Entries.Count == 2 && reopened.Entries.Any(e => e.Note.Length > 0), "Offline note lost");
            Console.WriteLine("PASS streaming bookmark, markup, dictionary and topic reuse, search, filtering, edit and reopen");
            await CheckStoppedReview();
            await CheckRepeatedWord();
        }
        finally
        {
            release.TrySetResult(complete);
            main.Close();
            folder.Delete(true);
        }

        async Task CheckRepeatedWord()
        {
            const string line = "It was cold, and she got cold feet.";
            const string first = """{"meaning":"寒冷的","usage":"天气寒冷。"}""";
            const string second = """{"meaning":"胆怯的","usage":"在 cold feet 中表示临阵退缩。"}""";
            var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var star = main.Answer.Star;
            var book = main.Book;
            var initial = mock.Requests.Count;
            mock.StudyReply = (input, _) => input.Occurrence switch
            {
                "1" => delayed.Task,
                "2" => Task.FromResult(second),
                _ => Task.FromResult("天气很冷，她临阵退缩了。\n短语｜got cold feet｜临阵退缩\n本句用法｜感到胆怯。\n关键结构｜get cold feet\n例句｜I got cold feet.")
            };
            try
            {
                main.Result.Text = line;
                Click(main.Study);
                await Until(() => main.CopyNotes.IsEnabled, "cold feet");
                mock.StudyChunks = ["{\"meaning\":\"寒冷的\","];
                CardUiCheck.ClickWord(main.SourceLine, "cold");
                await Until(() => star.IsVisible && main.Answer.Heading.Text == "cold" && !main.CopyNotes.IsEnabled, "first cold streaming");
                Click(star);
                await Until(() => book.Entries.Any(e => e.Sentence == line && e.Pending) && star.IsEnabled, "save first cold");
                var draft = book.Entries.Single(e => e.Sentence == line);
                await Shot(main, "cold-first");
                mock.StudyChunks = [];
                CardUiCheck.ClickWord(main.Answer.ParentHeading, "cold");
                await Until(() => main.CopyNotes.IsEnabled && main.Answer.Heading.Gloss.Contains("胆怯"), "second cold");
                delayed.SetResult(first);
                await book.InitializeAsync();
                Require(book.Entries.Single(e => e.Sentence == line) == draft && Equals(star.Content, "☆"),
                    "Second cold completed or selected the pending first bookmark");
                await Shot(main, "cold-second");
                Click(star);
                await Until(() => star.IsEnabled && book.Entries.Count(e => e.Sentence == line) == 2, "save second cold");
                CardUiCheck.ClickWord(main.SourceLine, "cold");
                await Until(() => main.CopyNotes.IsEnabled && book.Entries.Any(e => e.Id == draft.Id && !e.Pending), "complete only the first cold");
                Require(Equals(star.Content, "★") && book.Entries.Single(e => e.Id == draft.Id).Meaning == "寒冷的",
                    "First bookmark lost weather definition");
                var reload = new Notebook(Path.Combine(folder.FullName, "Notebook.sqlite"));
                await reload.InitializeAsync();
                Require(reload.Entries.Count(e => e.Sentence == line) == 2 &&
                    reload.Entries.Single(e => e.Id == draft.Id).Details.Contains("天气") &&
                    reload.Entries.Single(e => e.Sentence == line && e.Id != draft.Id).Details.Contains("退缩") &&
                    reload.Terms.Count(t => t == "cold") == 1, "SQLite mixed meanings or duplicated sync terms");
                Click(main.OpenBook);
                var window = main.OwnedWindows.OfType<NotebookWindow>().Single();
                window.Query.Text = "cold";
                await Shot(window, "cold-notebook");
                window.Close();
                CardUiCheck.ClickWord(main.SourceLine, "cold", occurrence: 2);
                Require(Equals(star.Content, "★"), "Completed second cold lost its star");
                Click(star);
                await Until(() => star.IsEnabled && Equals(star.Content, "☆"), "remove only the second cold");
                CardUiCheck.ClickWord(main.SourceLine, "cold");
                Require(Equals(star.Content, "★") && book.Entries.Single(e => e.Sentence == line).Id == draft.Id &&
                    mock.Requests.Count == initial + 4, "Removing second cold affected the first or refetched a cached answer");
                Console.WriteLine("PASS pending and completed repeated-word stars, independent removal, SQLite reload and one sync term");
            }
            finally { delayed.TrySetResult(first); }
        }

        async Task CheckStoppedReview()
        {
            var sample = new SampleWindow { ShowInTaskbar = false };
            var follow = new FollowSession(async (_, token) => { await Task.Delay(Timeout.Infinite, token); return ""; });
            var model = ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address, allowText: true);
            var panel = new FollowWindow(follow, _ => throw new InvalidOperationException("Unexpected study"), () => model,
                _ => throw new InvalidOperationException("Unexpected copy"), main.Book);
            try
            {
                sample.Show();
                var target = Program.Target(sample);
                mock.Extract = (batch, _) => Task.FromResult(batch.Single().StartsWith("He wonders") ?
                    """[{"index":0,"kind":"词汇","quote":"wonders","meaning":"想知道"}]""" :
                    """[{"index":0,"kind":"短语","quote":"looked up to","meaning":"敬佩"}]""");
                follow.Start(target, model);
                panel.Show();
                var frames = new Dictionary<string, Guid>();
                foreach (string line in new[] { "He wonders why.", "I looked up to her." })
                {
                    var still = new CaptionStill("Sample", Task.FromResult(CaptionStill.Encode(
                        Enumerable.Repeat((byte)110, 320 * 180 * 4).ToArray(), 320, 180, null)));
                    frames.Add(line, still.Id);
                    follow.RecordStudy(target, line, still);
                    await follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
                }
                Click(panel.Stop);
                await Until(() => panel.ReviewPane.IsVisible && panel.Stop.IsVisible, "stopped summary");
                panel.UpdateLayout();
                var stars = LearningUiCheck.Descendants(panel.ReviewList).OfType<BookmarkButton>().ToArray();
                Require(stars.Length == 2, "Expected two summary stars");
                foreach (var star in stars) Click(star);
                await Until(() => main.Book.Entries.Count == 4 && main.Book.Stills.Count == 2, "stopped summary stars");
                Require(main.Book.Entries.Where(e => frames.ContainsKey(e.Sentence)).All(e => main.Book.Stills[e.Id] == frames[e.Sentence]),
                    "Review image belongs to another caption");
                Require(main.Book.Entries.Any(e => e is { Expression: "wonder", Sentence: "He wonders why." }) &&
                    main.Book.Entries.Any(e => e is { Expression: "look up to", Sentence: "I looked up to her." }) &&
                    mock.Requests.Count == 2 && mock.Batches.Count == 2, "Summary lost inflection, source or reused a request");
                await Shot(panel, "Summary-saved");
                Console.WriteLine("PASS stopped review: wonders / looked up to retained their sources and saved dictionary forms");
            }
            finally
            {
                panel.Close();
                sample.Close();
                await follow.Completion;
            }
        }
    }
}
