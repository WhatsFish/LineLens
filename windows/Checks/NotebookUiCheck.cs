using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using LineLens;
using static StudyCheck;

internal static class NotebookUiCheck
{
    private static CaptionStill Landscape()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(32, 65, 102), Color.FromRgb(255, 176, 102), 90),
                null, new Rect(0, 0, 960, 540));
            dc.DrawEllipse(Brushes.PeachPuff, null, new Point(660, 270), 75, 75);
            dc.DrawGeometry(Brushes.DarkSlateGray, null, Geometry.Parse("M0,200 L290,350 455,240 720,365 960,260 960,540 0,540 Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(22, 39, 54)), null,
                Geometry.Parse("M0,280 L385,435 720,380 960,315 960,540 0,540 Z"));
        }
        var bitmap = new RenderTargetBitmap(960, 540, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var bytes = new byte[960 * 540 * 4];
        bitmap.CopyPixels(bytes, 960 * 4, 0);
        return new("Evening in the valley", Task.Run(() => CaptionStill.Encode(bytes, 960, 540, null)));
    }

    internal static async Task Scenes(string? directory)
    {
        var folder = Directory.CreateTempSubdirectory("LineLens-scenes-");
        var book = new Notebook(Path.Combine(folder.FullName, "scene.sqlite"));
        var mock = new MaiMemoCheck();
        using var sync = new MaiMemoSync(book, null, mock);
        var window = new NotebookWindow(book, sync);
        // Attach the real client to a non-visible presentation source; no screen or keyboard capture.
        using var source = new HwndSource(new HwndSourceParameters("Notebook scenes") { WindowStyle = 0, Width = 960, Height = 1100 });
        var content = (Grid)window.Content;
        window.Content = null;
        var root = new Border { Child = content, Resources = window.Resources, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top };
        root.SetResourceReference(Border.BackgroundProperty, "Paper");
        TextElement.SetFontFamily(root, window.FontFamily);
        TextElement.SetFontSize(root, window.FontSize);
        root.SetResourceReference(TextElement.ForegroundProperty, "Ink");
        source.RootVisual = root;
        var still = Landscape();
        const string line = "I’m gonna make sure they dot their i’s and cross their t’s.";
        var dot = NotebookEntry.Create(new("词汇", "dot", "给字母加点"), line, pending: false);
        var day = NotebookEntry.Create(new("短语", "call it a day", "收工，结束今天的工作"),
            "We’ve been at this since sunrise. Let’s call it a day.", pending: false);
        var phrase = NotebookEntry.Create(new("短语", "dot the i’s and cross the t’s", "仔细核对每个细节"),
            line, "我会保证他们不漏掉一些细节。", pending: false);
        IEnumerable<Border> Thumbs() => LearningUiCheck.Descendants(window.Items).OfType<Border>()
            .Where(b => b.Name == "Thumbnail" && b.Background is ImageBrush);
        async Task Draw(string name, int width, int height, bool dark, double scale = 1)
        {
            root.Width = width;
            root.Height = height;
            window.ApplyTheme(dark);
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            await root.Dispatcher.InvokeAsync(root.UpdateLayout, DispatcherPriority.ApplicationIdle);
            if (window.Detail.Visibility == Visibility.Visible)
                await Until(() => LearningUiCheck.Descendants(window.Preview).OfType<Image>().Any(i => i.Source != null), "detail image");
            else
                await Until(() => Thumbs().Count() >= 2, "mixed thumbnails");
            root.UpdateLayout();
            Require(VisualTreeHelper.GetDpi(root).PixelsPerDip == scale && (window.Detail.Visibility == Visibility.Visible ||
                Thumbs().All(b => b.ActualWidth == 112 && b.ActualHeight == 63)), $"{name}: DPI or thumbnail size");
            if (directory != null) UiCapture.Save(UiCapture.Render(root, root.Background, 96 * scale), Path.Combine(directory, name + ".png"));
        }
        try
        {
            await PlayerPictureCheck.RunAsync(folder.FullName, directory);
            Require(window.Count.Text == "0 项" && window.Feedback.Text == "已收藏 0 项", "Empty notebook");
            await book.SaveAsync(dot, still);
            await book.SaveAsync(day);
            await book.SaveAsync(phrase, still);
            await Draw("still-list", 465, 540, true);
            Require(window.Feedback.Text == "连接墨墨，将收藏的生词加入学习计划。", "Disconnected footer");
            window.Items.SelectedIndex = 0;
            await Draw("still-detail", 420, 540, false);
            Click(window.Back);
            await mock.ConnectForScene(sync);
            await book.ReconcileAsync([], [dot.Term, day.Term]);
            await Draw("still-list-light", 520, 680, false);
            await Draw("still-list-150", 520, 680, false, 1.5);
            var labels = LearningUiCheck.Descendants(window.Items).OfType<TextBlock>().Select(t => t.Text).ToArray();
            Require(labels.Count(t => t == "✓") == 2 && labels.Contains("已收藏 · 墨墨待确认") &&
                !labels.Contains("已在墨墨学习计划"), "Confirmation hierarchy");
            window.Items.SelectedIndex = 0;
            Click(window.RemoveStill);
            await Until(() => book.Stills.Count == 1 && window.IsEnabled, "single removal");
            Require(book.Entries.Count == 3 && book.Stills[dot.Id] == still.Id, "Shared picture removed");
            Click(window.Back);
            for (int i = 0; i < 120; i++)
            {
                var entry = (i % 5) switch
                {
                    0 => dot, 1 => day, 2 => phrase with { Kind = "搭配" },
                    3 => dot with { Kind = "语境", Expression = "context" }, _ => day with { Kind = "句式", Expression = "pattern" }
                };
                await book.SaveAsync(entry with { Id = Guid.NewGuid(), Sentence = $"{i}. {entry.Sentence}" }, i % 3 == 0 ? null : still);
            }
            await Draw("still-mixed", 465, 540, true);
            Require(book.Entries.Count == 123 && window.Count.Text == "123 项" && window.Feedback.Text == "已收藏 123 项",
                "Wrong bookmark total");
            Require(book.Terms.Count() == 3, "Sync count must exclude context, patterns and duplicates");
            await mock.CheckScene(sync, phrase.Term, day.Term);
            const string summary = "墨墨已确认 2/3";
            window.Items.ScrollIntoView(window.Items.Items[^1]);
            await root.Dispatcher.InvokeAsync(root.UpdateLayout, DispatcherPriority.ApplicationIdle);
            Require(window.Items.ItemContainerGenerator.ContainerFromIndex(122) != null &&
                window.Memo.TranslatePoint(new Point(0, window.Memo.ActualHeight), root).Y <= root.ActualHeight &&
                window.Feedback.Text == summary, "Scroll or sync statistics");
            window.Kind.SelectedItem = "短语";
            window.Query.Text = "收工";
            Require(window.Count.Text == "123 项" && window.Feedback.Text == summary, "Filter changed global totals");
            Click(window.Select);
            window.Items.SelectAll();
            Require(window.Count.Text == "123 项" && window.Items.SelectedItems.Count == 25 && window.Delete.IsEnabled,
                "Total count, filtered selection or batch action");
            Click(window.Select);
            await book.SaveAsync(day with { Expression = "finish work" });
            Require(window.Feedback.Text == "墨墨已确认 2/4", "Edited expression");
            await book.RemoveAsync(new HashSet<Guid> { day.Id });
            Require(window.Count.Text == "122 项" && window.Feedback.Text == summary, "Removed expression");
            Console.WriteLine($"PASS 96/144 DPI, 112x63 DIP, 123 项 / 已收藏 123 项 / {summary}; last row, 25 filtered selections, edit/delete");
        }
        finally
        {
            source.RootVisual = null;
            window.Close();
            // Recycled rows may still have a thumbnail read open when the source detaches.
            for (int attempt = 0; ; attempt++)
            {
                try { folder.Delete(true); break; }
                catch (IOException ex) when (ex.HResult == unchecked((int)0x80070020) && attempt < 20)
                { await Task.Delay(50); }
            }
        }
    }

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
        var picture = Landscape();
        var capture = new FollowSession(dataFolder: folder.FullName,
            readFrame: (_, _) => Task.FromResult(new CaptionFrame(source, Still: picture)));
        var main = new MainWindow(new SettingsStore(Path.Combine(folder.FullName, "test.dat")), null,
            mock.Address, _ => throw new InvalidOperationException("Unexpected copy"), () => [], folder.FullName, follow: capture);
        async Task Shot(Window window, string name)
        {
            await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            if (directory != null) await Program.ScreenshotAsync(window, Path.Combine(directory, name + ".png"));
        }
        try
        {
            main.Show();
            Console.WriteLine($"Notebook desktop DPI: {VisualTreeHelper.GetDpi(main).PixelsPerInchX}");
            await Until(() => main.ModelName.Text.Contains(ModelSettings.DefaultModel), "mock ready");
            await SetPermission(main, true);
            Click(main.Sample);
            await main.ReadCaptionAsync();
            Require(main.Result.Text == source, "Controlled caption");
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
            await Until(() => main.Book.Entries.Count == 2 && main.Book.Stills.Count == 2, "word saved");
            Require(main.Book.Stills.Values.All(id => id == picture.Id) &&
                !System.Text.Json.JsonSerializer.Serialize(mock.Requests).Contains(picture.Source), "AI frame identity or privacy");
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
            await Until(() => window.RemoveStill.IsVisible && LearningUiCheck.Descendants(window.Preview)
                .OfType<TextBlock>().Any(t => t.Text == picture.Source), "picture and source");
            await Shot(window, "Notebook");
            Require(LearningUiCheck.Descendants(window.Preview).OfType<Pronunciation>().Single().Children.Count == 1,
                "Missing phrase pronunciation in notebook");
            Click(window.RemoveStill);
            await Until(() => window.IsEnabled && !window.RemoveStill.IsVisible && main.Book.Stills.Count == 1, "remove picture");
            Require(main.Book.Entries.Count == 2 && main.Book.Stills.Values.Single() == picture.Id, "Shared still lost");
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
            Require(reopened.Entries.Count == 2 && reopened.Entries.Any(e => e.Note.Length > 0) &&
                reopened.Stills.Values.Single() == picture.Id, "Offline note or picture lost");
            Click(main.Settings);
            var toggle = main.Preferences!.SaveStills;
            Require(toggle.IsChecked == true, "Unset still preference");
            toggle.IsChecked = false;
            toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Require(!capture.SaveStills && !new FollowSession(dataFolder: folder.FullName).SaveStills &&
                main.Book.Stills.Count == 1, "Disabled preference erased pictures or failed to persist");
            toggle.IsChecked = true;
            toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Require(capture.SaveStills && new FollowSession(dataFolder: folder.FullName).SaveStills, "Re-enable stills");
            Click(main.ReturnToStudy);
            Console.WriteLine("PASS picture and source, remove one shared still, persisted off/on preference");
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
                Require(!book.Stills.ContainsKey(draft.Id), "Typed sentence inherited an unrelated picture");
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
                await Until(() => main.Book.Entries.Count == 4 && main.Book.Stills.Count == 3, "stopped summary stars");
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
