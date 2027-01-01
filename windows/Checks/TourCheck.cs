using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LineLens;
using static StudyCheck;

internal static class TourCheck
{
    private sealed class RecoveryApi : HttpMessageHandler
    {
        internal readonly TaskCompletionSource Expire = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string token = request.Headers.Authorization!.Parameter!;
            string endpoint = request.RequestUri!.Segments.Last();
            int step = ++Calls;
            if (step == 1)
            {
                Require(endpoint == "query" && token == "old", "Wrong retry");
                await Expire.Task.WaitAsync(ct);
                return new(HttpStatusCode.Unauthorized);
            }
            Require(token == "replacement", "Stale credential");
            string json = (step, endpoint) switch
            {
                (2, "query_study_records") => """{"count":1}""",
                (3, "query") => """{"voc":[{"id":"1","spelling":"turn down"},{"id":"2","spelling":"turn"}]}""",
                (4, "query_study_records") => """{"records":[]}""",
                (5, "add_words") => """{"added_count":2}""",
                (6, "query_study_records") => """{"records":[{"voc_id":"1"},{"voc_id":"2"}]}""",
                _ => throw new InvalidOperationException("Duplicate or unexpected request")
            };
            return new(HttpStatusCode.OK) { Content = new StringContent(json) };
        }
    }

    public static async Task RunAsync(string? directory)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var store = new SettingsStore(Path.Combine(folder.FullName, "model.dat"));
            MainWindow Start()
            {
                var window = new MainWindow(store, null, availableWindows: () => [], dataFolder: folder.FullName);
                window.StartOnboarding();
                window.ApplyTheme(false);
                return window;
            }
            var main = Start();
            main.Show();
            await Task.Delay(150);
            Capture(main, directory, "start");
            var tour = main.Tour!;
            Require(tour.TrySample.IsVisible && tour.ConnectModel.IsVisible && tour.LocalFollow.IsVisible &&
                !tour.ReturnHome.IsVisible, "First launch should offer the two main actions and a subtitle skip");
            main.ApplyTheme(true);
            Capture(main, directory, "welcome-dark");
            var play = tour.PlayAsync(false);
            Capture(main, directory, "waiting");
            Require(tour.Waiting.IsVisible && tour.Source.Text.Replace("\r", "") == StudyLesson.Line.Replace(", but ", ",\nbut "), "Incomplete source");
            CardUiCheck.ClickWord(tour.Source, "turn");
            await play;
            Require(tour.Card.Heading.Text == "turn" && tour.Card.ParentHeading.Text == "turn down" &&
                tour.Card.WordVoices.Children.Count == 2 && tour.Card.ParentVoice.Children.Count == 1, "Skip or voices");
            Click(tour.Card.Star);
            Click(tour.Card.ParentStar);
            await Until(() => Equals(tour.Card.Star.Content, "★") && Equals(tour.Card.ParentStar.Content, "★"), "separate bookmarks");
            Capture(main, directory, "word");
            Click(tour.ReturnPhrase);
            Require(tour.Card.Sections.Children.Count == 6 && Equals(tour.Card.Star.Content, "★"), "Missing full phrase");
            Capture(main, directory, "phrase");
            string[] labels = ["turn down", "perks", "I was about to", "win someone over"];
            for (int i = 0; i < labels.Length; i++)
            {
                Click((Button)tour.Card.Choices.Children[i]);
                Require(tour.Card.Heading.Text == labels[i] && tour.Card.Sections.Children.Count > 0, labels[i]);
                if (i == 1)
                {
                    Click((Button)tour.Card.Pages.Children[1]);
                    Require(tour.Card.Sections.Children.OfType<TextBlock>().Single().Text == "例句", "Perks example");
                }
            }
            foreach (var target in WordLookup.Tokens(StudyLesson.Line))
            {
                CardUiCheck.ClickWord(tour.Source, target.Word);
                Require(tour.Card.Heading.Text == target.Word && tour.Card.Form.Text.Length > 0, target.Word);
            }
            Click(tour.ReturnPhrase);
            Require(tour.Card.Heading.Text == labels[^1], "Lost choice after word lookup");
            tour.Back();
            await tour.PlayAsync(true);
            Require(!tour.Waiting.IsVisible && tour.Card.Sections.Children.Count == 6 &&
                Equals(tour.Card.Star.Content, "☆"), "Reduced motion or stale bookmarks");
            tour.Back();
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            VisualTreeHelper.SetRootDpi(main, new DpiScale(1.5, 1.5));
            main.InvalidateMeasure();
            await Task.Delay(100);
            Capture(main, directory, "welcome-narrow");
            Require(tour.LocalFollow.TranslatePoint(new Point(0, tour.LocalFollow.ActualHeight), tour).Y <= tour.ActualHeight &&
                tour.Welcome.ActualWidth <= tour.ActualWidth, "Clipped subtitle link");
            main.ApplyTheme(false);
            Capture(main, directory, "welcome-narrow-light");
            main.ApplyTheme(true);
            var clock = Stopwatch.StartNew();
            play = tour.PlayAsync(false);
            await Until(() => tour.Card.Translation.Text.Length > 0 && tour.Card.IsVisible, "first translation");
            var first = clock.ElapsedMilliseconds;
            Require(first >= 350 && tour.Card.Translation.Text.Length < StudyLesson.Translation.Length, "No timed reveal");
            await Until(() => tour.Card.Sections.Children.Count == 2, "first section");
            Capture(main, directory, "stream");
            await play;
            Console.WriteLine($"Offline: first={first} ms, complete={clock.ElapsedMilliseconds} ms");
            Require(tour.Card.Sections.Children.Count == 6 && tour.Scroll.ScrollableWidth == 0, "Narrow layout");
            Capture(main, directory, "narrow");
            tour.Back();
            Require(main.Book.Entries.Count == 0 && !main.Memo.Busy && main.Book.Imported.Count == 0 &&
                main.Result.Text == "" && !store.Exists, "Sample escaped to production");
            Click(main.Tour!.LocalFollow);
            Require(store.Read().LocalOnly && main.FollowToggle.ContextMenu.Items.OfType<MenuItem>()
                .Single(i => i.IsCheckable) is { IsChecked: false, IsEnabled: false }, "Local picker");
            main.FollowToggle.ContextMenu.IsOpen = false;
            main.Close();
            main = Start();
            main.Show();
            Require(main.Tour == null && store.Load() == null, "Lost local choice");
            Click(main.TourButton);
            main.UpdateLayout();
            Require(main.Tour!.LocalFollow.IsVisible && main.Tour.ReturnHome.IsVisible, "Missing subtitle-only reentry");
            Click(main.Tour.ReturnHome);
            main.Close();
            string local = folder.CreateSubdirectory("local").FullName;
            await CheckLocal(local, directory);
            await using var mock = new MockTutor();
            await mock.StartAsync();
            store.Save(ModelSettings.Magpie("mock", mock.Address, allowText: true));
            var original = File.ReadAllBytes(Path.Combine(folder.FullName, "model.dat"));
            main = Start();
            main.Show();
            await main.Book.InitializeAsync();
            Require(main.Tour == null, "Existing user was interrupted");
            main.Result.Text = "Keep this draft.";
            Click(main.TourButton);
            Capture(main, directory, "welcome-return");
            Require(!main.Tour!.LocalFollow.IsVisible && main.Tour.ReturnHome.IsVisible, "Skip could unset an existing service");
            await main.Tour!.PlayAsync(true);
            CardUiCheck.ClickWord(main.Tour.Source, "turn");
            Click(main.Tour.Card.Star);
            await Until(() => Equals(main.Tour.Card.Star.Content, "★"), "isolated bookmark");
            main.Tour.Back();
            Click(main.Tour.ReturnHome);
            Require(main.Result.Text == "Keep this draft." && main.Book.Entries.Count == 0 && !main.Book.Terms.Any() &&
                mock.CatalogRequests == 0 && mock.Requests.IsEmpty && mock.Batches.IsEmpty && mock.Validations == 0 &&
                mock.Lookups.IsEmpty && mock.Lines.IsEmpty, "Configured tour leaked data or altered the draft");
            main.Close();
            Require(store.Load()?.AllowText == true && original.SequenceEqual(File.ReadAllBytes(Path.Combine(folder.FullName, "model.dat"))),
                "Replaying the tour changed the selected service or credentials");
            var book = new Notebook(Path.Combine(local, "Notebook.sqlite"));
            await book.InitializeAsync();
            Require(book.Terms.ToHashSet().SetEquals(["turn", "turn down"]), "Local entries lost after restart");
            string file = Path.Combine(folder.FullName, "maimemo.dat");
            File.WriteAllBytes(file, System.Security.Cryptography.ProtectedData.Protect(
                """{"Token":"old","Automatic":true}"""u8.ToArray(), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
            using var locked = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var recovery = new RecoveryApi();
            using var sync = new MaiMemoSync(book, folder.FullName, recovery);
            var window = new NotebookWindow(book, sync);
            window.Show();
            Click(window.Recover);
            Require(sync.ReadFailed && window.Recover.IsEnabled && recovery.Calls == 0, "Locked retry sent a request");
            Capture(window, directory, "retry");
            locked.Dispose();
            Click(window.Recover);
            Click(window.Recover);
            Require(sync.Busy && !window.Recover.IsEnabled && recovery.Calls == 1, "Duplicate footer request");
            recovery.Expire.SetResult();
            await Until(() => !sync.Busy, "401 response");
            Require(sync.Expired && sync.PreferAutomatic && !sync.Automatic && Equals(window.Recover.Content, "更新令牌"),
                "Expiry did not suspend automatic sync");
            Capture(window, directory, "expired");
            var dialog = window.Dispatcher.InvokeAsync(() =>
            {
                var memo = window.OwnedWindows.OfType<MaiMemoWindow>().Single();
                try
                {
                    Require(memo.Automatic.IsChecked == true && memo.Login.IsVisible, "Replacement lost opt-in");
                    Capture(memo, directory, "replace");
                    memo.Secret.Password = "replacement";
                    Click(memo.Connect);
                }
                finally { memo.Close(); }
            });
            Click(window.Recover);
            await dialog;
            await Until(() => sync.Connected, "replacement");
            await sync.Completion.WaitAsync(TimeSpan.FromSeconds(12));
            Require(recovery.Calls == 6 && book.Imported.SetEquals(["turn", "turn down"]) && sync.Automatic, "Recovery did not add once");
            await sync.DisconnectAsync();
            Require(!window.Recover.IsVisible && book.Imported.Count == 0 && book.Entries.Count == 2 &&
                !File.Exists(file) && !sync.PreferAutomatic, "Disconnect left state");
            window.Close();
            Console.WriteLine("PASS offline lesson, local restart, DPAPI retry, 401, replacement, one add, disconnect");
        }
        finally { folder.Delete(true); }
    }

    private static async Task CheckLocal(string folder, string? directory)
    {
        var store = new SettingsStore(Path.Combine(folder, "model.dat"));
        store.Write(new([], null, LocalOnly: true));
        var video = new SampleWindow();
        string line = "Good idea. What do you think?";
        var follow = new FollowSession((_, _) => Task.FromResult(line), folder);
        var main = new MainWindow(store, null, dataFolder: folder, follow: follow, availableWindows: () => []);
        try
        {
            video.Show();
            main.Show();
            main.ShowStudyShortcut(VideoChord.Study);
            main.ShowFollowShortcut(VideoChord.Follow);
            main.MaskHint.Text = VideoChord.Mask.ToString();
            main.MaskKey.Visibility = Visibility.Visible;
            main.ApplyTheme(false);
            await main.Book.InitializeAsync();
            Capture(main, directory, "local-home");
            Click(main.PreviewGuide);
            main.HandleShortcut(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None);
            Require(main.Preview == null && main.Result.Text == "", "Preview changed empty home");
            Click(main.TryLine);
            Require(main.Result.Text == StudyLesson.Line && main.Answer.Translation.Text == StudyLesson.Translation &&
                main.ExampleTip.IsVisible, "Local lesson");
            Capture(main, directory, "local-first");
            main.ApplyTheme(true);
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            VisualTreeHelper.SetRootDpi(main, new DpiScale(1.5, 1.5));
            main.InvalidateMeasure();
            await Task.Delay(100);
            CardUiCheck.ClickWord(main.SourceLine, "turn");
            Require(main.Answer.Heading.Gloss.Contains("转弯") && main.Answer.ParentHeading.Gloss.Contains("拒绝") &&
                main.Answer.WordVoices.Children.Count == 2 && main.Back.IsVisible, "Real word and phrase");
            Capture(main, directory, "local-word");
            Click(main.PreviewExample);
            var lesson = main.Preview!;
            Capture(main, directory, "offline-word");
            Require(lesson.Card.Heading.Gloss.Contains("拒绝") && lesson.Card.Choices.Children.Count == 4, "Context preview");
            Click(lesson.Card.Star);
            Click(lesson.Card.ParentStar);
            await Until(() => Equals(lesson.Card.ParentStar.Content, "★"), "temporary example star");
            Click(lesson.ReturnPhrase);
            Capture(main, directory, "offline-narrow");
            Click(lesson.Card.Star);
            await Until(() => Equals(lesson.Card.Star.Content, "☆"), "temporary unstar");
            main.Width = 580;
            main.Height = 750;
            await Task.Delay(100);
            Capture(main, directory, "offline");
            main.HandleShortcut(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None);
            Require(main.Book.Entries.Count == 0 && main.Answer.Heading.Gloss.Contains("转弯") &&
                main.Answer.Star.IsVisible, "Preview leaked into local");
            Click(main.Answer.Star);
            await Until(() => main.Book.Entries.Count == 1, "local word");
            Click(main.Answer.ParentStar);
            await Until(() => main.Book.Entries.Count == 2, "local phrase");
            Require(main.Book.Terms.ToHashSet().SetEquals(["turn", "turn down"]) && main.ExampleSaved.IsVisible &&
                main.Book.Entries.All(e => !e.Pending && e.Translation == StudyLesson.Translation), "Local sync candidates");
            Click(main.Back);
            Click(main.ReplaceLine);
            main.Result.Text = "The perks include xyzzyqqq.";
            Click(main.Study);
            CardUiCheck.ClickWord(main.SourceLine, "perks");
            Require(main.Answer.Form.Text.StartsWith("perk  /") && !main.Answer.Translation.IsVisible, "Real inflection");
            CardUiCheck.ClickWord(main.SourceLine, "xyzzyqqq");
            Require(main.Status.Text.Contains("未收录") && !main.Answer.Star.IsVisible && main.Back.IsVisible, "Dictionary miss");
            Click(main.Back);
            var target = Program.Target(video);
            main.OnShortcut(() => target);
            var panel = main.Reading!;
            async Task Settle()
            {
                await Task.Delay(300);
                await panel.Dispatcher.InvokeAsync(panel.UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
            await Settle();
            Require(panel.ActualHeight < 260 && panel.Explanation.OfflineHint.IsVisible &&
                !panel.Retry.IsVisible && !panel.Copy.IsVisible, "Short sentence panel");
            Capture(panel, directory, "local-sentence-panel");
            line = "Maybe we should try a cake assortment from the bakery.";
            main.OnShortcut(() => target);
            await Settle();
            double height = panel.ActualHeight;
            CardUiCheck.ClickWord(panel.Explanation.SourceLine, "assortment");
            await Settle();
            Require(panel.ActualHeight > height && panel.Explanation.Heading.Gloss.Contains("分类") &&
                panel.Explanation.WordVoices.TranslatePoint(new Point(0, panel.Explanation.WordVoices.ActualHeight), panel).Y
                    <= panel.Footer.TranslatePoint(new Point(), panel).Y, "Panel did not grow");
            Capture(panel, directory, "local-word-panel");
            Click(panel.Back);
            await Settle();
            Require(Math.Abs(panel.ActualHeight - height) < 1, "Panel did not shrink");
            Capture(panel, directory, "local-restored-panel");
            line = string.Join(" ", Enumerable.Repeat(line, 35));
            main.OnShortcut(() => target);
            await Settle();
            var scroll = panel.Explanation.DetailScroll!;
            scroll.ScrollToEnd();
            await Settle();
            Require(scroll.VerticalOffset > 0 && scroll.ScrollableWidth == 0 && panel.Dismiss.IsVisible, "Long panel scroll");
            Capture(panel, directory, "local-scroll");
            line = "Let's call it a day.";
            main.OnFollowShortcut(target);
            await Until(() => follow.History.Current != null, "local history");
            Require(!follow.Learning.Enabled && !main.FollowPanel!.OptIn.IsEnabled, "Unconfigured AI enabled");
            Click(main.FollowPanel!.LiveCard);
            await Until(() => main.Reading?.Explanation.OfflineHint.IsVisible == true, "history reading");
            CardUiCheck.ClickWord(main.Reading!.Explanation.SourceLine, "call");
            Require(main.Reading.Explanation.ParentHeading.Text == "call it a day", "Local history phrase");
            follow.Stop();
            await follow.Completion;
            Require(follow.History.Lines.Count == 1 && !follow.Learning.Used, "History lost or extracted");
            Console.WriteLine("PASS local study, offline preview isolation, panel resize/scroll, follow history");
        }
        finally { main.Close(); video.Close(); }
    }

    private static void Capture(Window window, string? directory, string name)
    {
        window.UpdateLayout();
        if (directory == null) return;
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        UiCapture.Save(UiCapture.Render(root, window.Background, VisualTreeHelper.GetDpi(window).PixelsPerInchX),
            Path.Combine(directory, name + ".png"));
    }
}
