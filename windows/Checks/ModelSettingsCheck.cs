using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LineLens;
using Microsoft.AspNetCore.Http;
using static StudyCheck;

internal static class ModelSettingsCheck
{
    public static async Task RunAsync(string? directory)
    {
        await using var mock = new MockTutor();
        await mock.StartAsync();
        var folder = Directory.CreateTempSubdirectory("LineLens-ModelCheck-");
        var path = Path.Combine(folder.FullName, "test.dat");
        var store = new SettingsStore(path);
        try
        {
            if (directory != null) await Screenshot(store, directory, folder.FullName);
            var draft = new SettingsPage(store, ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address));
            Require(!draft.Test.IsEnabled && draft.ShareText.IsChecked == false, "Discovery granted consent");
            Click(draft.Refresh);
            await Until(() => draft.Refresh.IsEnabled, "refresh models");
            Require(draft.Models.Length == 2 && mock.Validations == 0 && mock.Requests.IsEmpty, "Refresh sent text");
            await Save(draft);
            Require(store.Load() is { AllowText: false, NeedsValidation: true } && mock.Validations == 0,
                "Local-only save bypassed onboarding or sent text");
            draft = new SettingsPage(store, store.Load());
            draft.ShareText.IsChecked = true;
            Require(draft.Test.IsEnabled && Equals(draft.Enable.Content, "验证并保存"), "Missing explicit onboarding");
            await Save(draft);
            Require(store.Load() is { AllowText: true, NeedsValidation: false } && mock.Validations == 1 &&
                mock.Requests.IsEmpty && mock.Batches.IsEmpty, "First save did not send only the sample");
            draft = new SettingsPage(store, store.Load());
            draft.Protocol.SelectedIndex = 0;
            Require(draft.ShareText.IsChecked == false, "Changed protocol retained permission");
            draft.Streaming.IsChecked = false;
            draft.Secret.Password = mock.Key;
            draft.ShareText.IsChecked = true;
            await Save(draft);
            var saved = store.Load();
            Require(saved is { AllowText: true, Streaming: false, Chat: true } && saved.Key == mock.Key
                && File.ReadAllBytes(path).AsSpan().IndexOf(Encoding.UTF8.GetBytes(mock.Key)) < 0 && mock.Validations == 1,
                "Direct save, DPAPI or streaming option failed");
            draft = new SettingsPage(store, saved);
            draft.ShareText.IsChecked = false;
            await Save(draft);
            Require(store.Load()?.AllowText == false && mock.Validations == 1, "Revocation transmitted text");
            store.Save(null);

            draft = new SettingsPage(store, ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address));
            draft.ShareText.IsChecked = true;
            foreach (string text in new[] { "OK", "我喜欢温咖啡。\n词汇｜lukewarm｜微温的", "我喜欢温咖啡。\n词汇｜iced｜冰的\n本句用法｜这里讲温度。" })
            {
                mock.Respond = (context, _) => context.Response.WriteAsJsonAsync(new
                    { output = new[] { new { type = "message", content = new[] { new { text } } } } });
                Click(draft.Enable);
                await Until(() => draft.Enable.IsEnabled, "incomplete sample");
                Require(!store.Exists && draft.Error.Text.Contains("缺少"), "Accepted incomplete sample");
            }
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            mock.Respond = async (context, _) =>
            {
                started.TrySetResult();
                await release.Task;
                await context.Response.WriteAsJsonAsync(new { output = new[] { new { type = "message",
                    content = new[] { new { text = "我喜欢温咖啡。\n词汇｜lukewarm｜微温的\n本句用法｜这里形容咖啡的温度。" } } } } });
            };
            Click(draft.Enable);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            draft.Address.Text += "/changed";
            Require(!draft.Test.IsEnabled && draft.Enable.IsEnabled && draft.Secret.Password.Length == 0,
                "Changing receiver did not cancel validation");
            release.SetResult();
            await Task.Delay(150);
            Require(!store.Exists && draft.Error.Text == "", "Late validation saved a changed draft");
            draft.Dispose();
            mock.Respond = null;
            draft = new SettingsPage(store, ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address));
            draft.ShareText.IsChecked = true;
            Click(draft.Test);
            await Until(() => draft.Test.IsEnabled, "test only");
            Require(!store.Exists && draft.Error.Text.Contains("精读通过"), "Test persisted a profile");
            await Save(draft);
            Require(mock.Validations == 2 && store.Load()?.AllowText == true, "Reposted after explicit test");
            Console.WriteLine("PASS WPF first validation, invalid and stale responses, test reuse, refresh, DPAPI, save and revoke");
            await CheckDeepSeekPreview(mock);
            await CheckProfiles(store, path);
            await CheckKimiContention();
            await CheckConnections(store, path, folder.FullName, directory);
            await CheckLocalDiscovery(store, folder.FullName, directory);
            await CheckSwitch(store, folder.FullName, directory);
            await CheckInlineConsent(store, path, folder.FullName, directory);
        }
            finally
            {
                store.Save(null);
                folder.Delete(true);
            }
        }

        private static async Task CheckInlineConsent(SettingsStore store, string path, string folder, string? directory)
        {
            await using var mock = new MockTutor();
            await mock.StartAsync();
            mock.ContinueStream.TrySetResult();
            store.Save(ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address));
            var video = new SampleWindow { ShowActivated = false, ShowInTaskbar = false };
            video.Show();
            var target = Program.Target(video);
            int captures = 0;
            const string line = "We decided to call it a day.";
            var follow = new FollowSession((_, _) => { captures++; return Task.FromResult(line); }, folder);
            var main = new MainWindow(store, null, dataFolder: folder, follow: follow)
                { Width = 492, Height = 610, ShowActivated = false, ShowInTaskbar = false };
            main.Show();
            static Button Access(MainWindow window)
            {
                window.UpdateLayout();
                return LearningUiCheck.Descendants(window.Preferences!.Rows).OfType<Button>().Single(b =>
                    b.IsVisible && System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "TextPermission");
            }
            async Task Shot(FrameworkElement surface, string name)
            {
                await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
                if (directory != null) UiCapture.Save(UiCapture.Render(surface, surface == main.Content ? main.Background : Brushes.Transparent),
                    Path.Combine(directory, name + ".png"));
            }
            try
            {
                await main.Book.InitializeAsync();
                main.ApplyTheme(false);
                Click(main.Settings);
                await Shot((FrameworkElement)main.Content, "permission-settings");
                Require(Equals(Access(main).Content, "允许发送文字") && LearningUiCheck.Descendants(main.Preferences!.Rows)
                    .OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains(mock.Address)), "Missing current connection grant");
                Click(main.ReturnToStudy);
                main.Result.Text = line;
                Click(main.Study);
                await Shot((FrameworkElement)main.Content, "permission-home");
                Require(main.Permission.IsVisible && main.Permission.Recipient.Text.Contains(mock.Address), "No home grant");
                Click(main.Permission.Decline);
                Require(!main.Permission.IsVisible && main.Result.Text == line && main.Study.IsEnabled, "Decline lost the sentence");
                Click(main.Study);
                main.Result.Text = "Changed.";
                Click(main.Permission.Allow);
                Require(!main.Permission.IsVisible && !store.Load()!.AllowText && mock.Requests.IsEmpty, "Edited prompt granted consent");
                main.OnShortcut(() => target);
                await Until(() => main.Reading?.Original.Text == line, "consent caption");
                await Shot(main.Reading!.Surface, "permission-reading");
                Require(captures == 1 && mock.Requests.IsEmpty && mock.Validations == 0, "Request before consent");
                var card = main.Reading!;
                Require(card.Permission.IsVisible && !card.Retry.IsVisible && card.Dismiss.IsVisible &&
                    card.Permission.Allow.TranslatePoint(new Point(0, card.Permission.Allow.ActualHeight), card).Y < card.ActualHeight &&
                    card.Permission.Decline.IsKeyboardFocused, "Unreachable permission actions or unsafe initial focus");
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Click(card.Permission.Allow);
                    Require(card.Permission.IsVisible && card.Activity.Text.Contains("保存") && mock.Requests.IsEmpty &&
                        !store.Load()!.AllowText, "Failure to persist sent the request");
                }
                Click(card.Permission.Allow);
                Click(card.Permission.Allow);
                await Until(() => main.CopyNotes.IsEnabled, "one-click study");
                Require(captures == 1 && mock.Requests.Single().Line == line && mock.Validations == 0 &&
                    new SettingsStore(path).Load() is { AllowText: true, NeedsValidation: false } && !follow.Learning.Enabled,
                    "Permission duplicated OCR, posted validation, started extraction or failed restart");
                Click(card.Dismiss);
                main.WindowState = WindowState.Normal;
                Click(main.Settings);
                await Shot((FrameworkElement)main.Content, "permission-revoke");
                Require(Equals(Access(main).Content, "撤回授权"), "Missing revoke");
                Click(Access(main));
                Require(!store.Load()!.AllowText && !main.CopyNotes.IsEnabled, "Revoke failed");
                main.OnShortcut(() => target);
                await Until(() => main.Reading?.Permission.IsVisible == true, "ask after revoke");
                var old = main.Reading!.Permission;
                main.HandleShortcut(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None);
                Click(old.Allow);
                Require(mock.Requests.Count == 1 && !store.Load()!.AllowText && main.Reading == null, "Esc allowed a late grant");
                main.WindowState = WindowState.Normal;
                main.Result.Text = "She was reluctant to call it a day.";
                await WordCheck.ChooseAsync(main, "reluctant");
                Require(main.Permission.Scope.Text.Contains("reluctant") && mock.Requests.Count == 1, "Lookup sent without consent");
                mock.FinishEntry.TrySetResult();
                Click(main.Permission.Allow);
                await Until(() => main.CopyNotes.IsEnabled, "continue word lookup");
                Require(mock.Requests.Count == 2 && mock.Lookups.Single().Focus == "reluctant", "Lookup resumed as sentence");
                Click(main.Settings);
                Click(Access(main));
                Click(main.Settings);
                Click(Access(main));
                Require(store.Load()!.AllowText && mock.Requests.Count == 2 && mock.Validations == 0 &&
                    mock.Batches.IsEmpty && !follow.Learning.Enabled, "Settings grant replayed text");
                Click(main.Settings);
                Click(Access(main));
                Click(main.Study);
                await Until(() => main.Permission.IsVisible, "prompt before external change");
                store.Save(ModelSettings.Magpie("other", mock.Address));
                Click(main.Permission.Allow);
                Require(store.Load() is { Model: "other", AllowText: false } && mock.Requests.Count == 2 &&
                    main.Status.Text.Contains("连接已更改"), $"Stale connection inherited consent: {main.Status.Text}, requests={mock.Requests.Count}");
                Console.WriteLine("PASS home/overlay grant, decline/edit/Esc, locked save, single capture and POST, lookup, revoke, restart, stale recipient");
            }
            finally { main.Close(); video.Close(); }
            store.Save(null);
            var discovered = new MainWindow(store, null, mock.Address, dataFolder: folder) { ShowInTaskbar = false };
            discovered.Show();
            try
            {
                await discovered.Book.InitializeAsync();
                await Until(() => discovered.ModelName.Text.Contains(ModelSettings.DefaultModel), "temporary Magpie");
                discovered.Result.Text = line;
                Click(discovered.Study);
                Require(!store.Exists && discovered.Permission.IsVisible, "Discovery implied permission");
                Click(discovered.Permission.Allow);
                await Until(() => discovered.CopyNotes.IsEnabled, "use unsaved Magpie");
                Require(store.Load() is { AllowText: true, Key: "" } granted && granted.Address == mock.Address &&
                    mock.Requests.Count == 3 && mock.Validations == 0, "Unsaved grant not bound to exact service");
            }
            finally { discovered.Close(); }
            store.Save(ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address));
            var source = new SampleWindow { ShowActivated = false, ShowInTaskbar = false };
            source.Show();
            var live = new FollowSession(async (_, token) => { await Task.Delay(Timeout.Infinite, token); return ""; }, folder);
            var viewer = new MainWindow(store, null, dataFolder: folder, follow: live) { ShowInTaskbar = false };
            viewer.Show();
            try
            {
                await viewer.Book.InitializeAsync();
                var videoTarget = Program.Target(source);
                viewer.OnFollowShortcut(videoTarget);
                var panel = viewer.FollowPanel!;
                live.RecordStudy(videoTarget, "Time to go home.");
                live.RecordStudy(videoTarget, line);
                Click(panel.LiveCard);
                await Until(() => viewer.Reading?.Permission.IsVisible == true, "history permission");
                live.RecordStudy(videoTarget, "Do not include this.");
                mock.ExpectedPrevious = "Time to go home.";
                Click(viewer.Reading!.Permission.Allow);
                await Until(() => viewer.CopyNotes.IsEnabled, "resume with frozen history");
                Require(mock.Requests.Count == 4 && mock.Requests.Last().Previous == mock.ExpectedPrevious &&
                    !live.Learning.Enabled && mock.Batches.IsEmpty, "History grant changed context or started extraction");
                Click(viewer.Reading.Dismiss);
                viewer.WindowState = WindowState.Normal;
                Click(viewer.Settings);
                Click(Access(viewer));
                LearningUiCheck.Toggle(panel.OptIn);
                await viewer.Dispatcher.InvokeAsync(panel.UpdateLayout, DispatcherPriority.ApplicationIdle);
                Require(panel.ExtractionPermission.IsVisible && !live.Learning.Enabled && mock.Batches.IsEmpty, "Premature extraction");
                if (directory != null) UiCapture.Save(UiCapture.Render(panel.PanelSurface, Brushes.Transparent),
                    Path.Combine(directory, "permission-follow.png"));
                Click(panel.ExtractionPermission.Decline);
                Require(!store.Load()!.AllowText && !live.Learning.Enabled, "Follow decline persisted");
                LearningUiCheck.Toggle(panel.OptIn);
                live.RecordStudy(videoTarget, "Only the current caption.");
                Click(panel.ExtractionPermission.Allow);
                await Until(() => mock.Batches.Count == 1, "explicit extraction");
                Require(mock.Batches.Single().SequenceEqual(["Only the current caption."]), "Replayed pre-consent captions");
                Click(viewer.Settings);
                Click(Access(viewer));
                live.RecordStudy(videoTarget, "Stay local.");
                Require(!live.Learning.Enabled && mock.Batches.Count == 1 && !store.Load()!.AllowText, "Revocation failed");
                Console.WriteLine("PASS unsaved Magpie, frozen context, no automatic extraction, follow decline and explicit start, no replay");
            }
            finally
            {
                viewer.FollowPanel?.Close();
                viewer.Close();
                source.Close();
                await live.Completion;
            }
        }

        private sealed class CatalogApi : HttpMessageHandler
        {
            public bool Offline = true;
            public bool TimedOut;
            public List<string> Routes { get; } = [];

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                var uri = request.RequestUri!;
                Routes.Add(uri.AbsoluteUri);
                Require(request.Method == HttpMethod.Get && request.Content == null &&
                    request.Headers.CacheControl is { NoCache: true, NoStore: true }, "Discovery must only read uncached catalogs");
                Require(uri.Host == "127.0.0.1" && uri.AbsolutePath == "/v1/models" && request.Headers.Authorization == null,
                    "Unexpected local address or key");
                if (Offline)
                {
                    if (uri.Port == 3425) throw new HttpRequestException();
                    if (uri.Port == 11434) return new(HttpStatusCode.OK) { Content = new StringContent("""{"data":[]}""") };
                    try { await Task.Delay(Timeout.Infinite, token); }
                    finally { TimedOut = true; }
                }
                string model = uri.Port switch { 3425 => "English", 11434 => "ollama-text", 1234 => "studio-text",
                    _ => throw new InvalidOperationException("Unexpected discovery port") };
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { data = new[] { new { id = model } } })) };
            }
        }

        private static async Task CheckConnections(SettingsStore store, string path, string folder, string? directory)
        {
            var key = Guid.NewGuid().ToString("N");
            var kimi = new ModelSettings { Provider = Provider.Catalog, PresetId = "moonshotai-cn", Model = "kimi-k3.2-flash",
                Address = "https://api.moonshot.cn/v1", Chat = true, Key = key, AllowText = true };
            foreach (bool allowed in new[] { false, true })
            {
                var legacy = new { Provider = 3, Model = "English", Address = ModelSettings.MagpieAddress,
                    Key = Guid.NewGuid().ToString("N"), Chat = false, AllowText = allowed, Streaming = false };
                var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(legacy), null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(path, bytes);
                var next = store.Read().Replace(null, kimi);
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    try { store.Write(next); throw new InvalidOperationException("Replaced a locked profile"); }
                    catch (StudyException) { }
                }
                var restart = new SettingsStore(path);
                Require(File.ReadAllBytes(path).SequenceEqual(bytes) && restart.Load() is
                    { Provider: Provider.Magpie, Chat: false, Model: "English", Streaming: false } restored &&
                    restored.AllowText == allowed && restored.Key == legacy.Key, "Interrupted migration lost the original profile");
                restart.Write(next);
                Require(store.Read().Profiles.Length == 2 && store.Read().Profiles[0].AllowText == allowed &&
                    store.Load()?.Key == key && File.ReadAllBytes(path).AsSpan().IndexOf(Encoding.UTF8.GetBytes(key)) < 0,
                    "Migration lost consent or exposed a key");
            }
            var saved = store.Read();
            ModelSettings Custom(string host) => new() { Provider = Provider.Custom, Address = $"https://{host}.example.invalid/v1",
                Model = "fixture-text", Key = Guid.NewGuid().ToString("N"), Chat = true, AllowText = host == "a" };
            store.Write(new([saved.Profiles[1], saved.Profiles[0], Custom("a"), Custom("b")], "magpie"));
            var api = new CatalogApi();
            using var client = new HttpClient(api);
            var main = new MainWindow(store, null, dataFolder: folder)
                { Width = 492, Height = 610, ShowActivated = false, ShowInTaskbar = false, Opacity = 0, SettingsTransport = client };
            main.Show();
            try
            {
                await main.Book.InitializeAsync();
                await Until(() => api.TimedOut, "slow local catalog timeout");
                Click(main.Settings);
                var page = main.Preferences!;
                await Until(() => api.Routes.Count == 6, "startup and settings discovery");
                Require(api.Routes.Distinct().Count() == 3 && page.Rows.Items.Count == 4, "Unexpected discovery fan-out");
                async Task Shot(string name, int dpi)
                {
                    main.ApplyTheme(dpi == 144);
                    VisualTreeHelper.SetRootDpi(main, new DpiScale(dpi / 96d, dpi / 96d));
                    main.InvalidateMeasure();
                    await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
                    Require(page.SettingsScroll.ScrollableWidth == 0, "Connection page overflow");
                    if (directory != null)
                        UiCapture.Save(UiCapture.Render((FrameworkElement)main.Content, main.Background, dpi), Path.Combine(directory, name + ".png"));
                }
                await Shot("connections-narrow", 96);
                await Shot("connections-dark", 144);
                main.Width = 580;
                main.Height = 750;
                await Shot("connections-default", 96);
                await Shot("connections-default-dark", 144);
                Require(LearningUiCheck.Descendants(page.Rows).OfType<Button>().Count(b =>
                    System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("已选择 ")) == 1 &&
                    !LearningUiCheck.Descendants(page.Rows).OfType<TextBlock>().Any(t => t.Text == "已连接"), "Status and selection conflated");
                api.Offline = false;
                Click(page.Detect);
                await Until(() => page.Rows.Items.Count == 6, "local recheck without duplicate Magpie");
                Require(api.Routes.Count == 9 && store.Load()?.Key == saved.Profiles[0].Key, "Recheck changed saved credentials");
                await Shot("connections-detected", 144);
                Click(ConnectionButton(page, 1, true));
                Require(page.Secret.Password == key && page.Dashboard.NavigateUri.Host == "platform.moonshot.cn" &&
                    page.ProviderHint.Text.Contains("api.moonshot.cn") && !page.Advanced.IsExpanded, "Kimi editor or key entry");
                await Shot("connection-editor", 144);
                Click(page.BackToList);
                Click(page.AddService);
                Require(page.Secret.Password == "" && page.ShareText.IsChecked == false, "New connection inherited credentials");
                foreach (var id in new[] { "ollama", "lm-studio" })
                {
                    page.Service.SelectedItem = page.Service.Items.OfType<ComboBoxItem>().Single(i => i.Tag as string == id);
                    Require(page.Model.Text == (id == "ollama" ? "ollama-text" : "studio-text"), "Local model not selectable");
                }
                page.Model.Text = "manual";
                Require(page.Model.Text == "manual" && store.Load()?.Model == "English", "Detection overwrote a draft or active service");
                Click(main.ReturnToStudy);
                Click(page.Discard);
                var all = store.Read();
                store.Write(all.Replace(all.Profiles[0], null));
                Require(store.Read().Profiles.Length == 3 && store.Load()?.Model == "English", "Removing inactive profile changed selection");
                var remaining = store.Read();
                store.Write(remaining.Replace(remaining.Active, null));
                Require(store.Read().Profiles.Length == 2 && store.Load() == null, "Removal silently activated another service");
                Console.WriteLine("PASS interrupted DPAPI migration with/without consent, local offline/empty/timeout/recheck, Kimi and Magpie status, add/edit/remove");
            }
            finally { main.Close(); }
        }

        private sealed class LocalRoutes(MockTutor mock) : DelegatingHandler(new HttpClientHandler
            { AllowAutoRedirect = false, UseProxy = false, UseCookies = false })
        {
            internal bool Online;
            internal bool OnlyMagpie;
            internal List<int> Ports { get; } = [];

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                var uri = request.RequestUri!;
                Require(uri.Host == "127.0.0.1" && uri.Port is 3425 or 11434 or 1234 && request.Headers.Authorization == null,
                    "Local service received a key or unexpected address");
                if (request.Method == HttpMethod.Get)
                {
                    Require(uri.PathAndQuery == "/v1/models" && request.Content == null, "Discovery sent user content");
                    Ports.Add(uri.Port);
                    request.RequestUri = new Uri(mock.Address + (Online && (!OnlyMagpie || uri.Port == 3425) ? "" : "/denied") + "/models");
                }
                else
                {
                    Require(Online && uri.AbsoluteUri == ModelSettings.MagpieAddress + "/responses", "Unexpected generation");
                    request.RequestUri = new Uri(mock.Address + "/responses");
                }
                return base.SendAsync(request, token);
            }
        }

        private static async Task CheckLocalDiscovery(SettingsStore store, string folder, string? directory)
        {
            store.Save(null);
            await using var mock = new MockTutor();
            await mock.StartAsync();
            var routes = new LocalRoutes(mock);
            using var client = new HttpClient(routes);
            MainWindow Start()
            {
                var window = new MainWindow(store, null, availableWindows: () => [], dataFolder: folder)
                    { Width = 492, Height = 610, ShowActivated = false, ShowInTaskbar = false, Opacity = 0, SettingsTransport = client };
                window.StartOnboarding();
                window.Show();
                return window;
            }
            var main = Start();
            try
            {
                await main.Book.InitializeAsync();
                Require(main.Tour != null && routes.Ports.Count == 0, "Welcome probed services");
                Click(main.Tour!.ConnectModel);
                var page = main.Preferences!;
                await Until(() => page.EmptyList.Text.StartsWith("未检测") && mock.CatalogRequests == 3, "gated services");
                Require(main.SettingsBackLabel.Text == "返回入门" && page.Rows.Items.Count == 0 && !store.Exists,
                    "Wrong return destination or gated services auto-added");
                routes.Online = true;
                await Until(() => page.Rows.Items.Count == 3, "late local startup without manual refresh");
                Require(routes.Ports.Count == 6 && routes.Ports.Distinct().Count() == 3 && !store.Exists &&
                    main.ModelName.Text == "连接模型" && mock.Validations == 0, "Discovery activated or authorized a service");
                main.ApplyTheme(false);
                await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
                if (directory != null) UiCapture.Save(UiCapture.Render((FrameworkElement)main.Content, main.Background),
                    Path.Combine(directory, "local-services.png"));
                Click(ConnectionButton(page, 0, false));
                Require(page.Model.Text == ModelSettings.DefaultModel && page.ShareText.IsChecked == false &&
                    !page.KeyPanel.IsVisible && page.Secret.Password.Length == 0 && !store.Exists, "Anonymous selection asked for a token");
                await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
                if (directory != null) UiCapture.Save(UiCapture.Render((FrameworkElement)main.Content, main.Background),
                    Path.Combine(directory, "local-consent.png"));
                Click(main.ReturnToStudy);
                main.UpdateLayout();
                Require(main.Tour is { ReturnHome.IsVisible: false, LocalFollow.IsVisible: true } && !store.Exists &&
                    mock.Validations == 0 && mock.Requests.IsEmpty && mock.Batches.IsEmpty, "Back granted permission or left onboarding");
                Click(main.Tour!.LocalFollow);
                main.FollowToggle.ContextMenu.IsOpen = false;
                main.Close();
                main = Start();
                await main.Book.InitializeAsync();
                Require(main.Tour == null && store.Read().LocalOnly && routes.Ports.Count == 6, "Local restart probed or activated AI");
                Click(main.TourButton);
                Click(main.Tour!.ConnectModel);
                page = main.Preferences!;
                await Until(() => page.Rows.Items.Count == 3, "direct discovery after subtitle-only restart");
                Require(routes.Ports.Count == 9 && store.Load() == null && mock.Validations == 0, "Discovery left local mode");
                Click(ConnectionButton(page, 0, false));
                Require(page.ShareText.IsChecked == false && !page.KeyPanel.IsVisible && store.Read().LocalOnly,
                    "Selecting a detected service left local mode before confirmation");
                page.ShareText.IsChecked = true;
                Click(page.Enable);
                await Until(() => main.Preferences == null, "anonymous first connection");
                Require(!store.Read().LocalOnly && main.Result.Text == Tutor.Sample &&
                    store.Load() is { Provider: Provider.Magpie, Key: "", AllowText: true } && mock.Validations == 1 &&
                    mock.Batches.IsEmpty && mock.Requests.IsEmpty, "Expected only the fixed validation");
                Click(main.Settings);
                page = main.Preferences!;
                await Until(() => mock.CatalogRequests >= 12, "reopen local discovery");
                Require(main.SettingsBackLabel.Text == "返回精读" && page.Rows.Items.Count == 3, "Wrong return or duplicate saved and nearby Magpie");
                routes.Online = false;
                Click(page.Detect);
                await Until(() => page.Rows.Items.Count == 1, "unavailable transient rows removed");
                Require(store.Load()?.AllowText == true && mock.Validations == 1, "Discovery altered a saved connection");
                Click(page.AddService);
                Require(page.KeyPanel.IsVisible && page.Secret.Password.Length == 0, "Manual token entry unavailable");
                Click(page.BackToList);
                await Until(() => mock.CatalogRequests >= 18, "manual editor return recheck");
                Console.WriteLine("PASS welcome and local restart without probes, anonymous late discovery, back, direct selection, explicit validation x1 and deduplication");
            }
            finally { main.Close(); }
            store.Save(null);
            routes.Online = routes.OnlyMagpie = true;
            var single = Start();
            try
            {
                await single.Book.InitializeAsync();
                Click(single.Tour!.ConnectModel);
                await Until(() => single.ModelButton.ToolTip?.ToString()?.Contains("检测到 1") == true, "single local preset");
                Click(single.ReturnToStudy);
                single.Tour!.Back();
                single.Result.Text = "JSON.";
                Click(single.Study);
                Require(single.Permission.IsVisible && single.Permission.Recipient.Text.Contains(ModelSettings.MagpieAddress) &&
                    !store.Exists && mock.Requests.IsEmpty, "Discovery auto-selected the only model");
                Click(single.TourButton);
                single.Tour!.Back();
                Click(single.Permission.Allow);
                Require(!store.Exists && mock.Requests.IsEmpty && !single.Permission.IsVisible, "Tour left a stale grant active");
                Click(single.Study);
                Click(single.Permission.Allow);
                await Until(() => single.CopyNotes.IsEnabled, "single local grant");
                Require(store.Load() is { Provider: Provider.Magpie, Address: ModelSettings.MagpieAddress, AllowText: true } &&
                    mock.Requests.Single().Line == "JSON." && mock.Validations == 1, "Unexpected sample or wrong preset");
            }
            finally { single.Close(); }
        }

        private static async Task CheckSwitch(SettingsStore store, string folder, string? directory)
        {
            await using var a = new MockTutor();
            await using var b = new MockTutor();
            await a.StartAsync();
            await b.StartAsync();
            store.Save(null);
            var main = new MainWindow(store, null, dataFolder: folder) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            var late = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            main.StartOnboarding();
            main.Show();
            try
            {
                await main.Book.InitializeAsync();
                Require(main.Tour?.TrySample.IsVisible == true, "Missing first-run model entry");
                await Configure(main, a);
                Require(a.Validations == 1 && main.Result.Text == Tutor.Sample && main.Answer.Translation.Text == "我喜欢温咖啡。",
                    "First validation did not yield one reusable lesson");
                if (directory != null) await UiCapture.Home(main, directory, "first-lesson");
                Click(main.Study);
                await Until(() => main.CopyNotes.IsEnabled, "reuse validated card");
                Require(a.Validations == 1 && main.Status.Text.Contains("复用"), "Validation was posted twice");
                main.Result.Text = "Keep my draft.";
                Click(main.Settings);
                var page = main.Preferences!;
                Click(page.AddService);
                page.Service.SelectedIndex = (int)Provider.Custom;
                page.Address.Text = b.Address;
                page.Model.Text = "local-mock";
                page.Secret.Password = b.Key;
                Click(page.Enable);
                Require(store.Read().Profiles.Length == 2 && store.Load() is { AllowText: false, NeedsValidation: true } &&
                    b.Validations == 0, "Custom B inherited A permission");
                Click(main.Settings);
                page = main.Preferences!;
                Click(ConnectionButton(page, 0, true));
                Require(page.Secret.Password == b.Key && !page.Test.IsEnabled, "B editor leaked A key or permission");
                page.ShareText.IsChecked = true;
                Click(page.Enable);
                await Until(() => main.Preferences == null, "enable B");
                Require(b.Validations == 1 && main.Result.Text == "Keep my draft." && b.Requests.IsEmpty, "Draft replaced or sent");
                void SwitchTo(MockTutor expected)
                {
                    Click(main.Settings);
                    Click(ConnectionButton(main.Preferences!, 1, false));
                    Require(store.Load() is { AllowText: true } active && active.Address == expected.Address &&
                        active.Key == expected.Key && main.Preferences == null, "Switch lost receiver or permission");
                }
                SwitchTo(a);
                a.StudyReply = (_, _) => late.Task;
                Click(main.Study);
                await Until(() => a.Requests.Count == 1, "A in flight");
                var learning = main.Follow.Learning;
                learning.Enable(store.Load()!, new Caption("Never forward this.", DateTimeOffset.Now));
                learning.Observe(new Caption("Queued only.", DateTimeOffset.Now));
                Require(learning.PendingCount == 2 && learning.Busy, "No queued A extraction");
                SwitchTo(b);
                await learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
                Require(!learning.Enabled && learning.PendingCount == 0 && a.Batches.IsEmpty && b.Batches.IsEmpty &&
                    b.Requests.IsEmpty && main.Study.IsEnabled, "Switch forwarded a queued line");
                main.Result.Text = "We chose coffee.";
                b.StudyReply = (_, _) => Task.FromResult("我们选了咖啡。\n词汇｜coffee｜咖啡\n本句用法｜这里指饮品。");
                Click(main.Study);
                await Until(() => main.CopyNotes.IsEnabled, "B answer");
                late.SetResult("迟到。\n词汇｜draft｜草稿\n本句用法｜指草稿。");
                await Task.Delay(120);
                Require(main.Answer.Translation.Text == "我们选了咖啡。" && b.Requests.Single().Previous == "" &&
                    b.Batches.IsEmpty && a.Batches.IsEmpty, "Late A answer or context reached B");
                SwitchTo(a);
                Require(a.Validations == 1 && b.Validations == 1 && !main.CopyNotes.IsEnabled, "Switch retried validation or reused B answer");
                a.StudyReply = (_, _) => Task.FromResult("回到原服务。\n词汇｜coffee｜咖啡\n本句用法｜这里指饮品。");
                Click(main.Study);
                await Until(() => main.Answer.Translation.Text == "回到原服务。", "A after returning");
                Require(a.Requests.Count == 2 && b.Requests.Count == 1, "Switch back used the wrong custom endpoint");
                Console.WriteLine("PASS two same-model custom addresses, independent keys and grants, one sample, draft preserved, A in flight + queued -> B -> A");
            }
            finally { late.TrySetResult(""); main.Close(); }
        }

    private sealed class LoopbackChat(MockTutor mock) : DelegatingHandler(
        new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Require(request.RequestUri?.AbsoluteUri == "https://api.deepseek.com/chat/completions", "Unexpected Chat route");
            request.RequestUri = new Uri(mock.Address + "/chat/completions");
            return base.SendAsync(request, token);
        }
    }

    private static async Task CheckDeepSeekPreview(MockTutor mock)
    {
        using var client = new HttpClient(new LoopbackChat(mock));
        const string translation = "我喜欢温咖啡。";
        foreach (var (provider, model) in new[] { (Provider.Custom, "deepseek-flash"),
            (Provider.DeepSeek, "deepseek-flash"), (Provider.DeepSeek, "deepseek-v4-pro") })
        {
            var service = new ModelSettings { Provider = provider, Address = ModelSettings.DefaultAddress(Provider.DeepSeek),
                Model = model, Key = mock.Key, Chat = true, AllowText = true, Transport = client };
            bool repair = model == "deepseek-v4-pro";
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var preview = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int requests = 0;
            mock.Respond = async (context, body) =>
            {
                int attempt = Interlocked.Increment(ref requests);
                Require(body.GetProperty("stream").GetBoolean(), "DeepSeek must request SSE");
                const string detail = "本句用法｜这里形容咖啡的温度。";
                if (attempt == 2)
                {
                    var input = body.GetProperty("messages")[0].GetProperty("content").GetString()!;
                    using var fields = JsonDocument.Parse(input[(input.LastIndexOf('\n') + 1)..]);
                    Require(repair && fields.RootElement.GetProperty("expression").GetString() == "lukewarm" &&
                        body.GetProperty("thinking").GetProperty("type").GetString() == "disabled", "Unexpected detail repair");
                    await ModelCheck.Event(context, ModelCheck.Delta(true, detail));
                    await ModelCheck.Event(context, ModelCheck.Stop(true));
                    return;
                }
                if (!body.TryGetProperty("thinking", out var mode) || mode.GetProperty("type").GetString() != "disabled")
                {
                    await ModelCheck.Event(context, new { choices = new[] { new { delta = new { reasoning_content = "hidden" } } } });
                    await Task.Delay(300, context.RequestAborted);
                }
                await ModelCheck.Event(context, ModelCheck.Delta(true, translation + "\n"));
                await release.Task.WaitAsync(TimeSpan.FromSeconds(5), context.RequestAborted);
                await ModelCheck.Event(context, ModelCheck.Delta(true, "词汇｜lukewarm｜微温的\n" + (repair ? "" : detail)));
                await ModelCheck.Event(context, ModelCheck.Stop(true));
            };
            var session = new StudySession(Tutor.Sample, "", service);
            var view = new StudyView();
            view.Resources["Accent"] = Brushes.Teal;
            var timer = new Stopwatch();
            var stages = new Dictionary<ModelStage, double>();
            var load = session.LoadAsync(new(), default, card =>
            {
                view.Display(session, Tutor.Sample, "");
                if (card == null) return;
                Require(view.Translation.Text == translation, "Reasoning escaped into the study card");
                if (view.Translation.Visibility == Visibility.Visible && view.Visibility == Visibility.Visible)
                    preview.TrySetResult();
            }, progress: p =>
            {
                if (p.Stage == ModelStage.Sending) timer.Start();
                stages.TryAdd(p.Stage, timer.Elapsed.TotalMilliseconds);
            });
            double firstCard;
            try
            {
                await Task.WhenAny(load, preview.Task).WaitAsync(TimeSpan.FromSeconds(4));
                if (load.IsCompleted) await load;
                Require(preview.Task.IsCompletedSuccessfully && !load.IsCompleted && !stages.ContainsKey(ModelStage.Completed),
                    "The WPF card waited for completion instead of displaying the first line");
                firstCard = timer.Elapsed.TotalMilliseconds;
            }
            finally { release.TrySetResult(); }
            await load;
            Require(requests == (repair ? 2 : 1) && session.Card?.HasExplanation() == true &&
                stages.ContainsKey(ModelStage.Reasoning) == (provider == Provider.Custom),
                "Only official DeepSeek interactive Chat should skip the simulated thinking delay");
            Console.WriteLine($"DeepSeek loopback {provider}/{model}: headers={stages[ModelStage.StreamHeaders]:F2} ms, " +
                $"reasoning={stages.ContainsKey(ModelStage.Reasoning)}, text={stages[ModelStage.FirstText]:F2} ms, " +
                $"card={firstCard:F2} ms, first complete={stages[ModelStage.Completed]:F2} ms, POSTs={requests}");
        }
    }

    private static async Task CheckProfiles(SettingsStore store, string path)
    {
        foreach (int id in Enumerable.Range(0, 4))
        {
            var address = id == 2 ? "https://example.invalid/v1" : ModelSettings.DefaultAddress((Provider)id);
            var legacy = new { Provider = id, Address = address, Model = "legacy", Chat = id is 1 or 2, Key = Guid.NewGuid().ToString("N") };
            File.WriteAllBytes(path, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(legacy), null, DataProtectionScope.CurrentUser));
            var loaded = store.Load()!;
            Require((int)loaded.Provider == id && loaded.Key == legacy.Key && loaded.Address == address &&
                loaded.Chat == legacy.Chat && !loaded.AllowText && !loaded.NeedsValidation && loaded.Streaming, "Legacy DPAPI profile");
        }
        foreach (string id in ModelPreset.All.Select(p => p.Id).Append("magpie").Append("custom"))
        {
            store.Save(null);
            var preset = ModelPreset.All.SingleOrDefault(p => p.Id == id);
            var provider = id switch { "openai" => Provider.OpenAI, "deepseek" => Provider.DeepSeek,
                "magpie" => Provider.Magpie, "custom" => Provider.Custom, _ => Provider.Catalog };
            bool chat = preset?.Protocol == "chat" || id == "custom";
            var model = preset?.Models.FirstOrDefault() ?? (id == "magpie" ? ModelSettings.DefaultModel : "fixture-text");
            var address = preset?.Address ?? (id == "magpie" ? ModelSettings.MagpieAddress : "https://example.invalid/v1");
            var key = preset?.Local == true || id == "magpie" ? "" : Guid.NewGuid().ToString("N");
            var api = new SampleApi(address, model, key, chat, id == "moonshotai-cn");
            using var client = new HttpClient(api);
            var dialog = new SettingsPage(store, null, transport: client);
            if (provider == Provider.Catalog)
                dialog.Service.SelectedItem = dialog.Service.Items.OfType<ComboBoxItem>().Single(i => i.Tag as string == id);
            else dialog.Service.SelectedIndex = (int)provider;
            if (provider == Provider.Custom) dialog.Address.Text = address;
            dialog.Secret.Password = key;
            dialog.Model.Text = "manual";
            Click(dialog.Refresh);
            await Until(() => dialog.Refresh.IsEnabled, id + " models");
            Require(dialog.Models.SequenceEqual([model]) && dialog.Model.Text == "manual" && api.Calls.Count == 0, id + " manual/list");
            dialog.Model.SelectedItem = model;
            dialog.ShareText.IsChecked = true;
            await Save(dialog);
            var saved = store.Load()!;
            Require(saved.Model == model && saved.Provider == provider && saved.Address == address && saved.Key == key &&
                saved.Chat == chat && saved.AllowText && saved.Streaming && api.Calls.SequenceEqual(["study"]), id + " first save");
            var service = dialog.Value!;
            Require(ReferenceEquals(service.Transport, client), "Missing isolated transport");
            var study = new StudySession(Tutor.Sample, "", service);
            var timings = new StudyTimings();
            timings.Begin(new(), false, chat);
            bool preview = false, completed = false;
            await study.LoadAsync(new(), default, card =>
            {
                if (card?.Translation == "我喜欢温咖啡。" && !completed) preview = true;
            }, progress: p => { timings.Observe(p); completed |= p.Stage == ModelStage.Completed; });
            timings.Finish("完成");
            Require(preview && completed && study.Card is { Selected.Expression: "lukewarm", Selected.Meaning: "微温的" } &&
                study.Card.HasExplanation() && !timings.Entries.Single().Contains("coffee"), id + " sentence");
            var lookup = new StudySession(Tutor.Sample, "", service);
            await lookup.LoadAsync(new("lukewarm"), default, _ => { });
            Require(lookup.Card is { Selected.Expression: "lukewarm", Selected.Meaning: "微温的" }
                && lookup.Card.HasExplanation(), id + " lookup");
            var learning = new LearningSession();
            learning.Enable(service, new Caption(Tutor.Sample, DateTimeOffset.Now));
            learning.Finish();
            await learning.Completion.WaitAsync(TimeSpan.FromSeconds(2));
            Require(learning.Review.Single() is { Source: "I like lukewarm coffee.", Point.Quote: "lukewarm", Point.Meaning: "微温的" }
                && api.Calls.SequenceEqual(["study", "study", "lookup", "follow"]), id + " follow");
            var restored = new SettingsPage(store, saved, transport: client);
            Require(restored.ShareText.IsChecked == true && restored.Model.Text == model && restored.Secret.Password == key,
                id + " restart");
            if (saved.IsKimi)
            {
                Require(restored.FastStudy.Visibility == Visibility.Visible, "Kimi fast study hidden");
                restored.FastStudy.IsChecked = false;
                api.Fast = false;
                Click(restored.Test);
                await Until(() => restored.Test.IsEnabled, "Kimi standard reasoning");
                Require(restored.Error.Text.Contains("精读通过"), "Kimi fast opt-out");
            }
            int before = api.Calls.Count;
            restored.ShareText.IsChecked = false;
            await Save(restored);
            Require(store.Load() is { AllowText: false } revoked && (!revoked.IsKimi || !revoked.FastStudy)
                && api.Calls.Count == before, id + " revocation");
            var changed = new SettingsPage(store, saved, transport: client);
            changed.Service.SelectedIndex = (int)(provider == Provider.OpenAI ? Provider.Custom : Provider.OpenAI);
            Require(changed.ShareText.IsChecked == false && changed.Secret.Password == "", id + " receiver isolation");
            changed.Dispose();
            Console.WriteLine($"PASS simulated {id}/{model} {(chat ? "Chat" : "Responses")} list/manual, sample, study/lookup/follow, restart, revoke");
        }
    }

    private static async Task CheckKimiContention()
    {
        string key = Guid.NewGuid().ToString("N");
        var address = ModelSettings.DefaultAddress(Provider.Catalog, "moonshotai-cn");
        var api = new SampleApi(address, "kimi-k3.2-flash", key, true, true) { ThrottleNext = true };
        using var client = new HttpClient(api);
        var service = new ModelSettings { Provider = Provider.Catalog, PresetId = "moonshotai-cn", Address = address,
            Chat = true, Key = key, Model = "kimi-k3.2-flash", AllowText = true, Transport = client };
        var learning = new LearningSession();
        var dispatcher = Dispatcher.CurrentDispatcher;
        learning.Reset(() => { dispatcher.VerifyAccess(); throw new TargetUnavailableException("Source closed"); });
        learning.Enable(service, new Caption(Tutor.Sample, DateTimeOffset.Now));
        await learning.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Require(learning.Error == "Source closed" && learning.PendingCount == 1, "Invalid source did not pause");
        learning.Reset();
        var invalidated = new Caption(Tutor.Sample, DateTimeOffset.Now);
        learning.Enable(service, invalidated);
        invalidated.Improve("Not observed for extraction.");
        await learning.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Require(learning.Error == null && learning.PendingCount == 0 && api.Calls.Count == 0, "Obsolete batch was sent");
        learning.Reset(() => learning.Disable());
        learning.Enable(service, new Caption(Tutor.Sample, DateTimeOffset.Now));
        await learning.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Require(!learning.Enabled && api.Calls.Count == 0, "Revocation during admission posted a batch");
        // A phantom start in any of the cases above would block the manual pair after the 429.
        learning.Reset(dispatcher.VerifyAccess);
        learning.Enable(service, new Caption(Tutor.Sample, DateTimeOffset.Now));
        learning.Finish();
        await Until(() => learning.WaitStatus?.Contains("自动继续") == true, "background 429 cooldown");
        var timer = Stopwatch.StartNew();
        using var manual = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await new StudySession(Tutor.Sample, "", service).LoadAsync(new(), manual.Token, _ => { });
        await Until(() => learning.WaitStatus?.Contains("自动继续") == true, "manual reservation");
        await new StudySession(Tutor.Sample, "", service).LoadAsync(new("lukewarm"), manual.Token, _ => { });
        Require(api.Calls.SequenceEqual(["follow", "study", "lookup"]) && learning.Busy && learning.PendingCount == 1,
            "Kimi drain used the reserved manual slot");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        bool blocked = false;
        try
        {
            await Tutor.ExplainAsync(service, Tutor.Sample, stop.Token, progress: p =>
            {
                if (p.WaitStatus?.Contains("自动继续") == true) { blocked = true; stop.Cancel(); }
            });
            throw new InvalidOperationException("Fourth Kimi request escaped the rolling budget");
        }
        catch (OperationCanceledException) when (blocked) { }
        learning.Disable();
        await learning.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Require(api.Calls.Count == 3 && learning.WaitStatus == null && learning.End == ExtractionEnd.Cancelled,
            "Cancelled final batch leaked a retry");
        Console.WriteLine($"PASS simulated Kimi: invalid/empty/revoked batches cost 0 slots; follow 429 -> study -> lookup, cancelled drain; manual pair {timer.ElapsedMilliseconds} ms including shared cooldown");
    }

    internal sealed class SampleApi(string address, string model, string key, bool chat, bool fast) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];
        public bool Fast { get; set; } = fast;
        public bool ThrottleNext { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Require(request.Headers.Authorization?.ToString() == (key.Length == 0 ? null : "Bearer " + key), "Wrong credential");
            if (request.Method == HttpMethod.Get)
            {
                Require(request.RequestUri!.AbsoluteUri == address + "/models", "Catalog route");
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
                    { data = new[] { model, "qwen-vl-ocr", "video-1", "image-only", model }.Select(id => new { id }) })) };
            }
            Require(request.RequestUri!.AbsoluteUri == address + (chat ? "/chat/completions" : "/responses"), "Study route");
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var body = json.RootElement;
            Require(body.GetProperty("model").GetString() == model && body.GetProperty("stream").GetBoolean()
                && body.TryGetProperty("reasoning_effort", out var effort) == Fast && (!Fast || effort.GetString() == "low"), "Study options");
            string input = (chat ? body.GetProperty("messages")[0].GetProperty("content") : body.GetProperty("input")).GetString()!;
            using var payload = JsonDocument.Parse(input[(input.LastIndexOf('\n') + 1)..]);
            var data = payload.RootElement;
            bool follow = data.ValueKind == JsonValueKind.Array;
            Require(body.TryGetProperty("thinking", out var mode) == (model == "deepseek-flash" && !follow)
                && (mode.ValueKind == JsonValueKind.Undefined || mode.GetProperty("type").GetString() == "disabled"),
                "DeepSeek study/lookup or background thinking mode");
            Require(follow ? data.GetArrayLength() == 1 && data[0].GetString() == "I like lukewarm coffee."
                : data.GetProperty("current").GetString() == "I like lukewarm coffee." && data.GetProperty("previous").GetString() == "",
                "Only the fixed sample may be sent");
            string action = follow ? "follow" : data.GetProperty("focus").GetString() switch
                { "lukewarm" => "lookup", "" => "study", _ => throw new InvalidDataException("Wrong focus") };
            Calls.Add(action);
            if (ThrottleNext)
            {
                ThrottleNext = false;
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new(TimeSpan.FromSeconds(1));
                return response;
            }
            var answer = action switch
            {
                "lookup" => """{"meaning":"微温的","form":"形容词","usage":"描述咖啡不冷也不热。"}""",
                "follow" => """[{"quote":"lukewarm","index":0,"kind":"词汇","meaning":"微温的"}]""",
                _ => "我喜欢温咖啡。\n词汇｜lukewarm｜微温的\n本句用法｜这里形容咖啡的温度。"
            };
            int split = action == "study" ? answer.IndexOf('\n') + 1 : answer.Length / 2;
            var packets = new[] { ModelCheck.Delta(chat, answer[..split]), ModelCheck.Delta(chat, answer[split..]), ModelCheck.Stop(chat) };
            var events = string.Concat(packets.Select(packet => $"data: {JsonSerializer.Serialize(packet)}\n\n"));
            return new(HttpStatusCode.OK) { Content = new StringContent(events, Encoding.UTF8, "text/event-stream") };
        }
    }

    private static async Task Save(SettingsPage dialog)
    {
        Click(dialog.Enable);
        await Until(() => dialog.Enable.IsEnabled, "save model draft");
        Require(dialog.Value != null, "Settings failed: " + dialog.Error.Text);
        dialog.Dispose();
    }

    private static async Task Screenshot(SettingsStore store, string directory, string folder)
    {
        var main = new MainWindow(store, null, dataFolder: folder)
            { Width = 492, Height = 610, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        main.Show();
        try
        {
            await main.Book.InitializeAsync();
            Click(main.ModelButton);
            var page = main.Preferences!;
            Click(page.AddService);
            page.Model.Text = "English";
            page.ShareText.IsChecked = true;
            foreach (int dpi in new[] { 96, 120, 144 })
            {
                main.ApplyTheme(dpi == 144);
                await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
                VisualTreeHelper.SetRootDpi(main, new DpiScale(dpi / 96d, dpi / 96d));
                main.InvalidateMeasure();
                await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
                var actual = VisualTreeHelper.GetDpi(page.Model).PixelsPerDip;
                Require(actual == dpi / 96d, $"Model scale {actual} did not inherit {dpi} dpi");
                var bottom = page.Enable.TranslatePoint(new Point(0, page.Enable.ActualHeight), page).Y;
                string name = dpi == 96 ? "model-settings.png" : $"model-settings-{dpi}.png";
                UiCapture.Save(UiCapture.Render((FrameworkElement)main.Content, main.Background, dpi), Path.Combine(directory, name));
                Require(page.SettingsScroll.ScrollableWidth == 0 && page.Model.ActualWidth > 200 && bottom <= page.ActualHeight &&
                    page.ShareText.IsChecked == true && page.Model.Text == "English" && main.SettingsActivity.Text == "未保存",
                    $"Settings at {dpi} dpi: save bottom {bottom} / {page.ActualHeight}, model width {page.Model.ActualWidth}, consent {page.ShareText.IsChecked}");
            }
            Click(main.ReturnToStudy);
            Click(page.Discard);
        }
        finally { main.Close(); }
    }
}
