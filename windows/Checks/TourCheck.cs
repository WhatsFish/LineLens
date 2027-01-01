using System.IO;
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
            await CheckSetup(store, folder.FullName, directory);
            await using var mock = new MockTutor();
            await mock.StartAsync();
            store.Save(ModelSettings.Magpie("mock", mock.Address, allowText: true));
            var book = new Notebook(null);
            await book.SaveAsync(NotebookEntry.Create(new("短语", scene.Phrase, scene.Meaning), scene.Line, scene.Translation));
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
            Require(recovery.Calls == 6 && book.Imported.SetEquals([scene.Phrase]) && sync.Automatic, "Recovery did not add once");
            await sync.SetAutomaticAsync(false);
            await book.ReconcileAsync(book.Imported, []);
            await CompareMemo("ready");
            await sync.DisconnectAsync();
            Require(!window.Recover.IsVisible && book.Imported.Count == 0 && book.Entries.Count == 1 &&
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
                        panel.Pending.Text == (paused ? "同步已暂停" : "1 个词条待同步"), "Wrong primary action");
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
        async Task<MainWindow> Start(bool compact = false)
        {
            var host = new MainWindow(store, () => null, dataFolder: folder, memoHandler: api,
                register: (chord, _) => chord == VideoChord.Study ? throw new System.ComponentModel.Win32Exception(1409) : new MemoryStream())
            {
                SettingsTransport = client, VideoCheck = _ => Task.FromResult(issue),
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
        Click(main.Settings);
        var page = main.Preferences!;
        Require(!page.Troubleshooting.IsExpanded && page.ShowTray.IsChecked == true, "Preference defaults");
        page.ShowTray.IsChecked = false;
        page.ShowTray.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        page.RecheckVideo.BringIntoView();
        await Task.Delay(60);
        main.ApplyTheme(true);
        Capture(main, directory, "permission-on");
        main.ApplyTheme(false);
        issue = "Windows 当前不支持窗口取帧。";
        Click(page.RecheckVideo);
        Capture(main, directory, "permission-off");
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

    private static void Capture(Window window, string? directory, string name)
    {
        window.UpdateLayout();
        if (directory == null) return;
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        UiCapture.Save(UiCapture.Render(root, window.Background, VisualTreeHelper.GetDpi(window).PixelsPerInchX),
            Path.Combine(directory, name + ".png"));
    }
}
