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
                (3, "query") => """{"voc":[{"id":"1","spelling":"call it a day"}]}""",
                (4, "query_study_records") => """{"records":[]}""",
                (5, "add_words") => """{"added_count":1}""",
                (6, "query_study_records") => """{"records":[{"voc_id":"1"}]}""",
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
            var scene = ReferenceScene.Load();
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
            Require(tour.Waiting.IsVisible && tour.Source.Text.Replace("\r", "") == scene.Line.Replace(". ", ".\n"),
                "Incomplete source or missing sentence break");
            CardUiCheck.ClickWord(tour.Source, "call");
            await play;
            Require(tour.Card.Heading.Text == scene.Word && tour.Card.ParentHeading.Text == scene.Phrase &&
                tour.Card.WordVoices.Children.Count == 2 && tour.Card.ParentVoice.Children.Count == 1, "Skip or voices");
            Click(tour.Card.Star);
            Click(tour.Card.ParentStar);
            await Until(() => Equals(tour.Card.Star.Content, "★") && Equals(tour.Card.ParentStar.Content, "★"), "separate bookmarks");
            Capture(main, directory, "word");
            Click(tour.ReturnPhrase);
            Require(tour.Card.Sections.Children.Count == 6 && Equals(tour.Card.Star.Content, "★"), "Missing full phrase");
            Capture(main, directory, "phrase");
            foreach (var target in WordLookup.Tokens(scene.Line))
            {
                CardUiCheck.ClickWord(tour.Source, target.Word);
                Require(tour.Card.Heading.Text == target.Word && tour.Card.Form.Text.Length > 0, target.Word);
            }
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
            Require(first >= 1150 && tour.Card.Translation.Text.Length < scene.Translation.Length, "No timed reveal");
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
            CardUiCheck.ClickWord(main.Tour.Source, scene.Word);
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
            var book = new Notebook(null);
            await book.SaveAsync(NotebookEntry.Create(new("短语", scene.Phrase, scene.Meaning), scene.Line, scene.Translation));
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
            Require(recovery.Calls == 6 && book.Imported.SetEquals([scene.Phrase]) && sync.Automatic, "Recovery did not add once");
            await sync.DisconnectAsync();
            Require(!window.Recover.IsVisible && book.Imported.Count == 0 && book.Entries.Count == 1 &&
                !File.Exists(file) && !sync.PreferAutomatic, "Disconnect left state");
            window.Close();
            Console.WriteLine("PASS offline lesson, local restart, DPAPI retry, 401, replacement, one add, disconnect");
        }
        finally { folder.Delete(true); }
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
