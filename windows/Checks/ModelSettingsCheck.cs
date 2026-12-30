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
using System.Windows.Media.Imaging;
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
            if (directory != null) Screenshot(store, directory);
            var draft = new SettingsWindow(store, ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address));
            Require(!draft.Test.IsEnabled && draft.ShareText.IsChecked == false, "Discovery granted consent");
            Click(draft.Refresh);
            await Until(() => draft.Refresh.IsEnabled, "refresh models");
            Require(draft.Models.Length == 2 && mock.Validations == 0 && mock.Requests.IsEmpty, "Refresh sent text");
            Save(draft);
            Require(store.Load() is { AllowText: false, NeedsValidation: true } && mock.Validations == 0,
                "Local-only save bypassed onboarding or sent text");
            draft = new SettingsWindow(store, store.Load());
            draft.ShareText.IsChecked = true;
            Require(draft.Test.IsEnabled && Equals(draft.Enable.Content, "验证并保存"), "Missing explicit onboarding");
            Save(draft);
            Require(store.Load() is { AllowText: true, NeedsValidation: false } && mock.Validations == 1 &&
                mock.Requests.IsEmpty && mock.Batches.IsEmpty, "First save did not send only the sample");
            draft = new SettingsWindow(store, store.Load());
            draft.Protocol.SelectedIndex = 0;
            Require(draft.ShareText.IsChecked == false, "Changed protocol retained permission");
            draft.Streaming.IsChecked = false;
            draft.Secret.Password = mock.Key;
            draft.ShareText.IsChecked = true;
            Save(draft);
            var saved = store.Load();
            Require(saved is { AllowText: true, Streaming: false, Chat: true } && saved.Key == mock.Key
                && File.ReadAllBytes(path).AsSpan().IndexOf(Encoding.UTF8.GetBytes(mock.Key)) < 0 && mock.Validations == 1,
                "Direct save, DPAPI or streaming option failed");
            draft = new SettingsWindow(store, saved);
            draft.ShareText.IsChecked = false;
            Save(draft);
            Require(store.Load()?.AllowText == false && mock.Validations == 1, "Revocation transmitted text");
            store.Save(null);

            draft = new SettingsWindow(store, ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address));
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
            draft.Close();
            mock.Respond = null;
            draft = new SettingsWindow(store, ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address));
            draft.ShareText.IsChecked = true;
            Click(draft.Test);
            await Until(() => draft.Test.IsEnabled, "test only");
            Require(!store.Exists && draft.Error.Text.Contains("精读通过"), "Test persisted a profile");
            Save(draft);
            Require(mock.Validations == 2 && store.Load()?.AllowText == true, "Reposted after explicit test");
            Console.WriteLine("PASS WPF first validation, invalid and stale responses, test reuse, refresh, DPAPI, save and revoke");
            await CheckProfiles(store, path);
            await CheckKimiContention();
        }
        finally
        {
            store.Save(null);
            folder.Delete();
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
            var dialog = new SettingsWindow(store, null, transport: client);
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
            Save(dialog);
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
            var restored = new SettingsWindow(store, saved, transport: client);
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
            Save(restored);
            Require(store.Load() is { AllowText: false } revoked && (!revoked.IsKimi || !revoked.FastStudy)
                && api.Calls.Count == before, id + " revocation");
            var changed = new SettingsWindow(store, saved, transport: client);
            changed.Service.SelectedIndex = (int)(provider == Provider.OpenAI ? Provider.Custom : Provider.OpenAI);
            Require(changed.ShareText.IsChecked == false && changed.Secret.Password == "", id + " receiver isolation");
            changed.Close();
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

    private sealed class SampleApi(string address, string model, string key, bool chat, bool fast) : HttpMessageHandler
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

    private static void Save(SettingsWindow dialog)
    {
        dialog.ShowActivated = false;
        dialog.Opacity = 0;
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timeout.Tick += (_, _) => dialog.Close();
        timeout.Start();
        var click = dialog.Dispatcher.InvokeAsync(() => Click(dialog.Enable), DispatcherPriority.ApplicationIdle);
        bool? saved = dialog.ShowDialog();
        timeout.Stop();
        click.Task.GetAwaiter().GetResult();
        Require(saved == true, "Settings failed: " + dialog.Error.Text);
    }

    private static void Screenshot(SettingsStore store, string directory)
    {
        var dialog = new SettingsWindow(store, ModelSettings.Magpie("English"));
        var root = dialog.SettingsScroll;
        var bounds = new Rect(0, 0, 474, 940);
        root.Measure(bounds.Size);
        root.Arrange(bounds);
        root.UpdateLayout();
        Require(root.ScrollableWidth == 0 && root.ScrollableHeight == 0, "Settings clipped");
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(dialog.Background, null, bounds);
            dc.DrawRectangle(new VisualBrush(root)
                { AutoLayoutContent = false, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds }, null, bounds);
        }
        var bitmap = new RenderTargetBitmap((int)bounds.Width, (int)bounds.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Open(Path.Combine(directory, "model-settings.png"), FileMode.CreateNew);
        png.Save(output);
        dialog.Close();
    }
}
