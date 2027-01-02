using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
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
            if (request.Method == HttpMethod.Get && request.RequestUri!.IsLoopback) return new(HttpStatusCode.NotFound);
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
            await CheckSetup(store, folder.FullName, directory);
            string local = folder.CreateSubdirectory("local").FullName;
            await CheckLocal(local, directory);
            await using var mock = new MockTutor();
            await mock.StartAsync();
            store.Save(ModelSettings.Magpie("mock", mock.Address, allowText: true));
            var book = new Notebook(Path.Combine(local, "Notebook.sqlite"));
            await book.InitializeAsync();
            Require(book.Terms.ToHashSet().SetEquals(["turn", "turn down"]), "Local entries lost after restart");
            using (var blank = new MaiMemoSync(book, null, new RecoveryApi()))
            {
                var list = new NotebookWindow(book, blank);
                list.Show();
                Capture(list, directory, "notebook");
                var sheet = new MaiMemoWindow(blank) { Owner = list };
                sheet.Show();
                Capture(sheet, directory, "memo-sheet-connect");
                sheet.Close();
                list.Close();
            }
            string file = Path.Combine(folder.FullName, "maimemo.dat");
            File.WriteAllBytes(file, System.Security.Cryptography.ProtectedData.Protect(
                """{"Token":"old","Automatic":true}"""u8.ToArray(), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
            using var locked = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var recovery = new RecoveryApi();
            using var sync = new MaiMemoSync(book, folder.FullName, recovery);
            sync.StartRecovery();
            var window = new NotebookWindow(book, sync) { Width = 465, Height = 540 };
            window.ApplyTheme(true);
            window.Show();
            VisualTreeHelper.SetRootDpi(window, new DpiScale(1.5, 1.5));
            window.InvalidateMeasure();
            await Task.Delay(100);
            Require(!sync.PreferenceKnown, "Assumed an opt-in for a locked legacy credential");
            await sync.SetAutomaticAsync(false);
            await sync.SetAutomaticAsync(true);
            await CompareMemo("locked");
            Click(window.Recover);
            Require(sync.ReadFailed && window.Recover.IsEnabled && recovery.Calls == 0, "Locked retry sent a request");
            await Task.Delay(80);
            Capture(window, directory, "retry");
            locked.Dispose();
            Click(window.Recover);
            Click(window.Recover);
            Require(sync.Busy && !window.Recover.IsEnabled && recovery.Calls == 1, "Duplicate footer request");
            recovery.Expire.SetResult();
            await Until(() => !sync.Busy, "401 response");
            Require(sync.Expired && sync.PreferAutomatic && !sync.Automatic && Equals(window.Memo.Content, "更新墨墨令牌"),
                "Expiry did not suspend automatic sync");
            Capture(window, directory, "expired");
            var dialog = window.Dispatcher.InvokeAsync(() =>
            {
                var memo = window.OwnedWindows.OfType<MaiMemoWindow>().Single();
                try
                {
                    Require(memo.Panel.Automatic.IsChecked == true && memo.Panel.Login.IsVisible, "Replacement lost opt-in");
                    Capture(memo, directory, "replace");
                    memo.Panel.Secret.Password = "replacement";
                    Click(memo.Panel.Connect);
                }
                finally { memo.Close(); }
            });
            Click(window.Memo);
            await dialog;
            await Until(() => sync.Connected, "replacement");
            await sync.Completion.WaitAsync(TimeSpan.FromSeconds(12));
            Require(recovery.Calls == 6 && book.Imported.SetEquals(["turn", "turn down"]) && sync.Automatic, "Recovery did not add once");
            await sync.SetAutomaticAsync(false);
            await book.ReconcileAsync(book.Imported, []);
            await CompareMemo("ready");
            await sync.DisconnectAsync();
            Require(!window.Recover.IsVisible && book.Imported.Count == 0 && book.Entries.Count == 2 &&
                !File.Exists(file) && !sync.PreferAutomatic, "Disconnect left state");
            window.Close();
            Console.WriteLine("PASS DPAPI retry, 401, replacement, one add, disconnect");

            async Task CompareMemo(string state)
            {
                bool paused = state == "locked";
                foreach (bool dark in new[] { false, true })
                {
                    window.ApplyTheme(dark);
                    var sheet = new MaiMemoWindow(sync) { Owner = window };
                    sheet.Show();
                    var panel = sheet.Panel;
                    var suffix = state + (dark ? "-dark" : "");
                    if (dark)
                    {
                        sheet.Width = 380;
                        VisualTreeHelper.SetRootDpi(sheet, new DpiScale(1.5, 1.5));
                        sheet.InvalidateMeasure();
                    }
                    await Task.Delay(60);
                    Require(panel.Commands.IsVisible && !panel.Login.IsVisible && !panel.Connect.IsVisible &&
                        panel.Check.IsEnabled != paused && Equals(panel.Sync.Content, paused ? "重试读取" : "立即同步") &&
                        panel.Pending.Text == (paused ? "同步已暂停" : "2 个词条待同步"), "Wrong primary action");
                    Capture(sheet, directory, "memo-sheet-" + suffix);
                    Click(panel.Replace);
                    panel.Secret.Password = "discard";
                    Click(panel.Cancel);
                    Require(panel.Secret.Password == "" && panel.Commands.IsVisible && sync.ReadFailed == paused, "Update not cancelled");
                    sheet.Close();
                    using var transport = new HttpClient(new RecoveryApi());
                    var host = new MainWindow(store, null, mock.Address, availableWindows: () => [])
                        { SettingsTransport = transport, Width = dark ? 492 : 520, Height = dark ? 610 : 680 };
                    host.ApplyTheme(dark);
                    host.Show();
                    Click(host.Settings);
                    var settings = host.Preferences!;
                    settings.Memo.Bind(sync);
                    if (dark) VisualTreeHelper.SetRootDpi(host, new DpiScale(1.5, 1.5));
                    host.UpdateLayout();
                    settings.Memo.BringIntoView();
                    await Task.Delay(60);
                    Require(settings.Memo.IsVisible && settings.Memo.Pending.Text == panel.Pending.Text &&
                        settings.Memo.Automatic.IsChecked == panel.Automatic.IsChecked,
                        "Inline and dialog state differ");
                    Capture(host, directory, "memo-settings-" + suffix);
                    host.Close();
                }
                window.ApplyTheme(true);
            }
        }
        finally { folder.Delete(true); }
    }

    private sealed class SetupApi : HttpMessageHandler
    {
        internal int Probes, Generations, Tokens;
        internal readonly TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly System.IO.Pipelines.Pipe Stream = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Get)
            {
                Require(request.RequestUri!.IsLoopback && request.Headers.Authorization == null, "Discovery leaked credentials");
                Probes++;
                return request.RequestUri.Port == 3425 ? new(HttpStatusCode.OK)
                    { Content = new StringContent("""{"data":[{"id":"English"}]}""") } : new(HttpStatusCode.NotFound);
            }
            if (request.RequestUri!.AbsolutePath.EndsWith("query_study_records"))
            {
                Tokens++;
                return new(Tokens == 1 ? HttpStatusCode.Unauthorized : HttpStatusCode.OK)
                    { Content = new StringContent("""{"count":0}""") };
            }
            string body = await request.Content!.ReadAsStringAsync(ct);
            Require(body.Contains(StudyLesson.Line) && !body.Contains("Keep this draft") && !body.Contains(Tutor.Sample),
                "Wrong verification sentence or draft leaked");
            if (request.RequestUri.Port == 8910)
            {
                try { await Task.Delay(Timeout.Infinite, ct); }
                finally { Cancelled.SetResult(); }
            }
            if (++Generations == 1) return new(HttpStatusCode.Unauthorized);
            var content = new StreamContent(Stream.Reader.AsStream());
            content.Headers.ContentType = new("text/event-stream");
            return new(HttpStatusCode.OK) { Content = content };
        }

        internal async Task Write(string text) => await Stream.Writer.WriteAsync(Encoding.UTF8.GetBytes(
            "data: " + JsonSerializer.Serialize(new { type = "response.output_text.delta", delta = text }) + "\n\n"));
    }

    private static async Task CheckSetup(SettingsStore store, string folder, string? directory)
    {
        var api = new SetupApi();
        using var client = new HttpClient(api);
        string? issue = null;
        TaskCompletionSource<string?>? pendingVideo = null;
        async Task<MainWindow> Start(bool compact = false)
        {
            var host = new MainWindow(store, () => null, dataFolder: folder, memoHandler: api,
                register: (chord, _) => chord == VideoChord.Study ? throw new System.ComponentModel.Win32Exception(1409) : new MemoryStream())
            {
                SettingsTransport = client, VideoCheck = _ => pendingVideo?.Task ?? Task.FromResult(issue),
                Width = compact ? 492 : 536, Height = compact ? 610 : 719
            };
            host.StartOnboarding();
            host.ApplyTheme(compact);
            host.Show();
            if (compact) VisualTreeHelper.SetRootDpi(host, new DpiScale(1.5, 1.5));
            await host.Book.InitializeAsync();
            await Task.Delay(80);
            return host;
        }
        var main = await Start();
        var tour = main.Tour!;
        Capture(main, directory, "01-welcome");
        Require(tour.Welcome.IsVisible && api.Probes == 0, "Welcome probed services");
        Click(tour.ConnectModel);
        await Until(() => tour.Detected.Children.Count == 1, "anonymous discovery");
        Capture(main, directory, "02-model");
        Require(api.Probes == 3 && !store.Exists, "Premature save");
        Click((Button)tour.Cloud.Children[0]);
        Capture(main, directory, "02-key");
        tour.Editor!.Secret.Password = "unsaved";
        main.Close();
        main = await Start(true);
        tour = main.Tour!;
        Require(tour.Choices.IsVisible && tour.Editor == null && !store.Exists, "Resumed editor draft");
        Capture(main, directory, "02-model-compact");
        Click(tour.Manual);
        Click(tour.Manual.ContextMenu.Items.OfType<MenuItem>().Last());
        var custom = tour.Editor!;
        main.UpdateLayout();
        Require(custom.Address.IsVisible && custom.Protocol.IsVisible && custom.Secret.Password == "", "Missing custom fields");
        custom.Address.Text = "http://127.0.0.1:8910/v1";
        custom.Model.Text = "fixture";
        custom.ShareText.IsChecked = true;
        custom.Address.Text += "/other";
        Require(!custom.Enable.IsEnabled && custom.ShareText.IsChecked == false, "Changed receiver inherited consent");
        custom.ShareText.IsChecked = true;
        Click(custom.Enable);
        tour.Manual.ContextMenu.IsOpen = false;
        tour.Back();
        await api.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Require(!store.Exists && tour.Choices.IsVisible, "Back persisted custom receiver");
        Click(tour.Skip);
        Require(store.Read().LocalOnly && api.Generations == 0, "Local skip sent data");
        Capture(main, directory, "02-local");
        Click(tour.Next);
        tour.Token.Password = "not-saved";
        main.Close();
        main = await Start();
        tour = main.Tour!;
        Require(tour.Step == SetupStep.Memo && tour.Token.Password == "" && !tour.Next.IsEnabled, "Restored token draft");
        Capture(main, directory, "03-memo");
        issue = "Windows 当前不支持窗口取帧。";
        Click(tour.Skip);
        Capture(main, directory, "04-screen");
        Click(tour.Skip);
        Capture(main, directory, "05-manual");
        tour.Back();
        issue = null;
        Click(tour.Next);
        Require(tour.Step == SetupStep.Video && tour.Skip.Visibility == Visibility.Collapsed, "Recheck failed");
        Capture(main, directory, "04-granted");
        Click(tour.Next);
        Capture(main, directory, "05-local");
        Require(tour.Ready.Children.Count == 3 && main.Bindings!.Study == VideoChord.AlternateStudy, "Wrong shortcut fallback");
        Click(tour.Next);
        main.Close();
        int probes = api.Probes;
        main = await Start();
        Require(main.Tour == null && api.Probes == probes, "Local-only upgrade restarted onboarding or probed");
        main.Result.Text = "Keep this draft.";
        Click(main.TourButton);
        tour = main.Tour!;
        Click(tour.ConnectModel);
        await Until(() => tour.Detected.Children.Count == 1, "re-entered discovery");
        Click((Button)tour.Detected.Children[0]);
        var editor = tour.Editor!;
        Capture(main, directory, "02-magpie");
        Require(!editor.Enable.IsEnabled && editor.Model.Text == "English", "Missing detected model or implicit consent");
        editor.ShareText.IsChecked = true;
        Click(editor.Enable);
        await Until(() => editor.Error.Text.Contains("API Key"), "retryable validation failure");
        Require(store.Load() == null && api.Generations == 1, "Failed validation saved");
        Capture(main, directory, "02-failed");
        Click(editor.Enable);
        Click(editor.Enable);
        await api.Write("我本来都想推掉这份工作了，可那些福利让我动了心。\n");
        await Until(() => editor.Error.Text.Contains("福利"), "streamed verification");
        Require(store.Load() == null, "Saved before final response");
        Capture(main, directory, "02-stream");
        await api.Write("短语｜turn down｜拒绝，婉拒\n词汇｜perks｜额外福利\n句式｜I was about to｜我正要……\n短语｜won me over｜赢得某人的好感或支持\n本句用法｜turn down the job 是拒绝这份工作。换成 turn down the volume，意思就变成了调低音量。\n关键结构｜turn down + 名词\n例句｜Why turn it down? 干吗拒绝？");
        await api.Stream.Writer.WriteAsync("data: {\"type\":\"response.completed\"}\n\n"u8.ToArray());
        await Until(() => tour.Verified.IsVisible, "verified result");
        Require(api.Generations == 2 && tour.Translation.Text.Contains("福利") && main.Result.Text == "Keep this draft." &&
            store.Load() is { AllowText: true, Model: "English" }, "Duplicate validation, lost draft or incorrect card");
        Capture(main, directory, "02-verified");
        tour.Back();
        Capture(main, directory, "02-saved");
        Click(tour.Next);
        tour.Token.Password = "bad";
        Click(tour.Next);
        await Until(() => api.Tokens == 1 && !main.Memo.Busy, "token failure");
        Require(!main.Memo.Connected && tour.Login.IsVisible, "Failed token advanced");
        Capture(main, directory, "03-failed");
        tour.Automatic.IsChecked = false;
        tour.Token.Password = "valid";
        Click(tour.Next);
        await Until(() => tour.Step == SetupStep.Video, "validated memo transition");
        tour.Back();
        Capture(main, directory, "03-connected");
        Require(main.Memo.Connected && !main.Memo.Automatic && !tour.Login.IsVisible, "Wrong saved preference");
        main.Close();
        string file = Path.Combine(folder, "maimemo.dat");
        using (var locked = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            main = await Start();
            Capture(main, directory, "03-locked");
            main.Close();
            main = await Start(true);
            tour = main.Tour!;
            Capture(main, directory, "03-locked-compact");
            Click(tour.Next);
            Require(main.Memo.ReadFailed && api.Tokens == 2 && tour.Next.IsEnabled, "Locked retry sent request");
        }
        Click(tour.Next);
        Require(main.Memo.Connected && !main.Memo.Automatic && api.Tokens == 2, "Manual recovery submitted");
        issue = "Windows 当前不支持窗口取帧。";
        Click(tour.Next);
        Capture(main, directory, "04-screen-compact");
        Click(tour.Skip);
        Capture(main, directory, "05-manual-ai");
        main.Close();
        issue = null;
        main = await Start();
        Require(main.Tour?.Step == SetupStep.Ready, "Ready step lost");
        Capture(main, directory, "05-ready");
        Click(main.Tour!.Next);
        main.Close();
        main = await Start();
        Require(main.Tour == null, "Configured upgrade interrupted");
        pendingVideo = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Click(main.Settings);
        var page = main.Preferences!;
        await Until(() => !page.RecheckVideo.IsEnabled, "initial video check");
        main.UpdateLayout();
        double ShortcutTop() => page.Shortcuts.TranslatePoint(new Point(), page.Preferences).Y;
        double initialTop = ShortcutTop();
        Require(!page.VideoWarning.IsVisible && !page.VideoHelp.IsVisible && page.ShowTray.IsChecked == true,
            "Video check flashed or preferences changed");
        pendingVideo.SetResult(null);
        pendingVideo = null;
        await Until(() => page.RecheckVideo.IsEnabled, "healthy video check");
        main.UpdateLayout();
        Require(!page.VideoWarning.IsVisible && initialTop == ShortcutTop() &&
            initialTop == ((Border)page.Preferences.Children[0]).DesiredSize.Height, "Healthy video check left a gap");
        page.ShowTray.IsChecked = false;
        page.ShowTray.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (directory != null) await Task.Delay(400);
        main.ApplyTheme(true);
        Capture(main, directory, "permission-on");
        main.ApplyTheme(false);
        Capture(main, directory, "video-healthy");
        Click(main.ReturnToStudy);
        issue = "Windows 当前不支持窗口取帧。";
        Click(main.Settings);
        page = main.Preferences!;
        await Until(() => page.VideoWarning.IsVisible, "failed video check");
        if (directory != null) await Task.Delay(400);
        Capture(main, directory, "permission-off");
        Require(page.VideoIssue.Text.Contains(issue) && page.VideoIssue.Text.Contains("粘贴") &&
            page.RecheckVideo.IsVisible && ShortcutTop() > initialTop, "Missing actionable video failure");
        pendingVideo = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Click(page.RecheckVideo);
        Require(!page.RecheckVideo.IsEnabled && page.VideoWarning.IsVisible, "Retry dropped the failure or remained clickable");
        pendingVideo.SetResult(null);
        pendingVideo = null;
        issue = null;
        await Until(() => !page.VideoWarning.IsVisible, "video recovery");
        Capture(main, directory, "video-recovered");
        Require(ShortcutTop() == initialTop && !page.RecheckVideo.IsVisible, "Retry left an empty section");
        page.Diagnostics.IsExpanded = true;
        await Until(() => page.VideoHelp.IsVisible, "video tips under diagnostics");
        page.SettingsScroll.ScrollToEnd();
        if (directory != null) await Task.Delay(400);
        Capture(main, directory, "video-diagnostics");
        page.Diagnostics.IsExpanded = false;
        page.ShowTray.BringIntoView();
        page.SettingsScroll.ScrollToEnd();
        await Task.Delay(60);
        Capture(main, directory, "menu-bar");
        Click(page.LocalChoice);
        Require(store.Read() is { LocalOnly: true, Profiles: [{ AllowText: true }] }, "Local erased permission");
        Click(main.Settings);
        Capture(main, directory, "settings-local");
        Require(main.Preferences!.ShowTray.IsChecked == false, "Lost tray preference");
        Click(ConnectionButton(main.Preferences, 0, false));
        Require(store.Load() is { AllowText: true, Model: "English" } && api.Generations == 2, "Switch revalidated");
        main.Close();
        var active = store.Load()!;
        store.SetPermission(active, false, unsaved: false);
        issue = null;
        main = await Start();
        Require(main.Tour == null && store.Load()?.AllowText == false, "Revocation forced setup or granted consent");
        Click(main.TourButton);
        tour = main.Tour!;
        await Until(() => tour.IsLoaded, "configured tour reentry");
        Click(tour.ConnectModel);
        Click(tour.Next);
        Click(tour.Next);
        Click(tour.Next);
        main.UpdateLayout();
        Require(tour.Step == SetupStep.Ready && tour.Ready.Children.OfType<DockPanel>().First().Children.OfType<TextBlock>()
            .Any(label => label.Text == "暂停精读"),
            "Revoked profile got local dictionary instructions instead of the selected model path");
        Capture(main, directory, "05-revoked");
        issue = "Windows 当前不支持窗口取帧。";
        tour.Back();
        Click(tour.Skip);
        Require(tour.Ready.Children.OfType<DockPanel>().SelectMany(row => row.Children.OfType<TextBlock>())
            .Any(label => label.Text.Contains("精读整句")), "Revoked profile got incorrect paste instructions");
        issue = null;
        Click(tour.Next);
        main.Result.Text = "Keep this draft.";
        Require(Equals(main.Study.Content, "精读整句"), "Finish and home disagree on study mode");
        Click(main.Study);
        await Until(() => main.Permission.IsVisible, "permission after setup");
        Require(store.Load()?.AllowText == false && api.Generations == 2, "Setup granted or submitted a revoked draft");
        Click(main.Permission.Decline);
        main.Close();
        File.WriteAllBytes(file, System.Security.Cryptography.ProtectedData.Protect(
            """{"Token":"","Automatic":false,"Expired":true}"""u8.ToArray(), null,
            System.Security.Cryptography.DataProtectionScope.CurrentUser));
        store.Remember(SetupStep.Memo);
        main = await Start();
        tour = main.Tour!;
        Require(main.Memo.Expired && tour.Login.IsVisible && !tour.Next.IsEnabled &&
            tour.Automatic.IsChecked == false && tour.Instruction.Text.Contains("同一"), "Expired credentials lost preference");
        Capture(main, directory, "03-expired");
        tour.Token.Password = "replacement";
        Click(tour.Next);
        await Until(() => tour.Step == SetupStep.Video, "renewed token");
        Require(main.Memo.Connected && !main.Memo.Automatic && api.Tokens == 3, "Renewal changed automatic mode");
        Click(tour.Next);
        Click(tour.Next);
        main.Close();
        File.Delete(file);
        File.Delete(file + ".auto");
        Console.WriteLine("PASS five-step resume, draft isolation, anonymous probes, SSE, retry, token lock, fallback, local switch");
    }

    private static async Task CheckPreview(MainWindow main, string? directory)
    {
        Click(main.PreviewGuide);
        var preview = main.Preview!;
        var play = preview.PlayAsync(false);
        Capture(main, directory, "waiting");
        Require(preview.Waiting.IsVisible && preview.Source.Text.Replace("\r", "") == StudyLesson.DisplayLine, "Incomplete source");
        CardUiCheck.ClickWord(preview.Source, "turn");
        await play;
        var card = preview.Card;
        Require(card.Heading.Text == "turn" && card.ParentHeading.Text == "turn down" &&
            card.WordVoices.Children.Count == 2 && card.ParentVoice.Children.Count == 1, "Skip or voices");
        Click(card.Star);
        Click(card.ParentStar);
        await Until(() => Equals(card.Star.Content, "★") && Equals(card.ParentStar.Content, "★"), "separate bookmarks");
        Capture(main, directory, "word");
        Click(preview.ReturnPhrase);
        Require(card.Sections.Children.Count == 6 && Equals(card.Star.Content, "★"), "Missing full phrase");
        Capture(main, directory, "phrase");
        string[] labels = ["turn down", "perks", "I was about to", "win someone over"];
        for (int i = 0; i < labels.Length; i++)
        {
            Click((Button)card.Choices.Children[i]);
            Require(card.Heading.Text == labels[i] && card.Sections.Children.Count > 0, labels[i]);
            if (i == 1)
            {
                Click((Button)card.Pages.Children[1]);
                Require(card.Sections.Children.OfType<TextBlock>().Single().Text == "例句", "Perks example");
            }
        }
        foreach (var target in WordLookup.Tokens(StudyLesson.Line))
        {
            CardUiCheck.ClickWord(preview.Source, target.Word);
            Require(card.Heading.Text == target.Word && card.Form.Text.Length > 0, target.Word);
        }
        Click(preview.ReturnPhrase);
        Require(card.Heading.Text == labels[^1], "Lost choice after word lookup");
        await preview.PlayAsync(true);
        Require(!preview.Waiting.IsVisible && card.Sections.Children.Count == 6 &&
            Equals(card.Star.Content, "☆"), "Reduced motion or stale bookmarks");
        var clock = Stopwatch.StartNew();
        play = preview.PlayAsync(false);
        await Until(() => card.Translation.Text.Length > 0 && card.IsVisible, "first translation");
        var first = clock.ElapsedMilliseconds;
        Require(first >= 350 && card.Translation.Text.Length < StudyLesson.Translation.Length, "No timed reveal");
        await Until(() => card.Sections.Children.Count == 2, "first section");
        Capture(main, directory, "stream");
        await play;
        Require(card.Sections.Children.Count == 6 && preview.Scroll.ScrollableWidth == 0, "Narrow layout");
        main.HandleShortcut(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None);
        Require(main.Preview == null && main.Book.Entries.Count == 0 && !main.Memo.Busy &&
            main.Book.Imported.Count == 0 && main.Result.Text == "", "Sample escaped to production");
    }

    private static async Task CheckLocal(string folder, string? directory)
    {
        var store = new SettingsStore(Path.Combine(folder, "model.dat"));
        store.Write(new([], null, LocalOnly: true));
        var video = new SampleWindow();
        string line = "Good idea. What do you think?";
        var jpeg = Task.Run(() => CaptionStill.Encode(Enumerable.Repeat((byte)135, 320 * 180 * 4).ToArray(), 320, 180, null));
        var follow = new FollowSession(dataFolder: folder,
            readFrame: (_, _) => Task.FromResult(new CaptionFrame(line, Still: new("Sample", jpeg))));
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
            await CheckPreview(main, directory);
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
            var star = main.Reading.Explanation.Star;
            Click(star);
            await Until(() => star.IsEnabled && main.Book.Stills.Count == 1, "offline history picture");
            Require(main.Book.Stills.Values.Single() == follow.History.Lines.Single().Still?.Id, "Wrong offline frame");
            Click(star);
            await Until(() => star.IsEnabled && main.Book.Stills.Count == 0, "offline unstar");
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
