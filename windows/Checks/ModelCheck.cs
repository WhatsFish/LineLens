using System.Text.Json;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using LineLens;
using Microsoft.AspNetCore.Http;
using static StudyCheck;

internal static class ModelCheck
{
    internal static ModelSettings Local(MockTutor mock, bool chat, bool stream = true, string key = "") => new()
    {
        Provider = Provider.Custom, Address = mock.Address, Model = "fixture", Chat = chat,
        Key = key, Streaming = stream, AllowText = true
    };

    public static async Task RunAsync()
    {
        foreach (var preset in ModelPreset.All)
        {
            foreach (var fast in new[] { false, true })
            {
                var settings = new ModelSettings
                {
                    Provider = Provider.Catalog, PresetId = preset.Id, Address = preset.Address,
                    Model = preset.Models.FirstOrDefault() ?? "fixture", Chat = preset.Protocol == "chat", Key = "", FastStudy = fast
                };
                using var json = JsonDocument.Parse(Tutor.RequestBody(settings, "test"));
                var body = json.RootElement;
                Require(body.GetProperty("stream").GetBoolean() && body.TryGetProperty(settings.Chat ? "messages" : "input", out _)
                    && body.TryGetProperty("thinking", out var thinking) == (preset.Id == "deepseek")
                    && (thinking.ValueKind == JsonValueKind.Undefined || thinking.GetProperty("type").GetString() == "disabled")
                    && body.TryGetProperty("reasoning_effort", out var effort) == (fast && preset.Id == "moonshotai-cn")
                    && (effort.ValueKind == JsonValueKind.Undefined || effort.GetString() == "low"), preset.Id);
            }
        }
        foreach (var (model, chat, disabled) in new[] { ("deepseek-v4-pro", true, true), ("deepseek-v4-flash", true, true),
            ("deepseek-v4-flash-vision-exp", true, true), ("deepseek-reasoner", true, false), ("other", true, false),
            ("deepseek-flash", false, false) })
        {
            var settings = new ModelSettings { Provider = Provider.DeepSeek, Address = ModelSettings.DefaultAddress(Provider.DeepSeek),
                Model = model, Chat = chat, Key = "" };
            using var json = JsonDocument.Parse(Tutor.RequestBody(settings, "test"));
            Require(json.RootElement.TryGetProperty("thinking", out var mode) == disabled &&
                (!disabled || mode.GetProperty("type").GetString() == "disabled"), $"Unexpected thinking override: {model}, chat={chat}");
        }
        using var terra = JsonDocument.Parse(Tutor.RequestBody(ModelSettings.Magpie("copilot/gpt-6.1-terra"), "test"));
        Require(terra.RootElement.GetProperty("reasoning").GetProperty("effort").GetString() == "low", "Magpie fast mode");
        await using var mock = new MockTutor();
        await mock.StartAsync();
        foreach (bool chat in new[] { true, false }) await ProtocolAsync(mock, chat);
        Console.WriteLine("PASS loopback Chat and Responses: SSE, JSON, first line, private reasoning, errors and cancellation");
        await SchedulingAsync();
        await LimitsAsync(mock);
    }

    internal static async Task Event(HttpContext context, object packet)
    {
        if (!context.Response.HasStarted) context.Response.ContentType = "text/event-stream; charset=utf-8";
        await context.Response.WriteAsync($"data: {JsonSerializer.Serialize(packet)}\n\n");
        await context.Response.Body.FlushAsync();
    }

    internal static object Delta(bool chat, string text) => chat
        ? new { choices = new[] { new { index = 0, delta = new { content = text } } } }
        : new { type = "response.output_text.delta", delta = text };

    internal static object Stop(bool chat) => chat
        ? new { choices = new[] { new { finish_reason = "stop", delta = new { } } } }
        : new { type = "response.completed" };

    private static async Task ProtocolAsync(MockTutor mock, bool chat)
    {
        int requests = 0;
        const string answer = "译文。\n正文 <think>literal</think>";
        const string prefixed = " \n<think>first</think> \r\n<think>second</think>\n" + answer;
        foreach (bool stream in new[] { true, false })
        {
            foreach (bool sse in new[] { true, false })
            {
                var stages = new List<ModelStage>();
                var previews = new List<string>();
                mock.Respond = async (context, body) =>
                {
                    Interlocked.Increment(ref requests);
                    Require(context.Request.Path == (chat ? "/v1/chat/completions" : "/v1/responses")
                        && body.GetProperty("stream").GetBoolean() == stream && body.EnumerateObject().Count() == 3,
                        "Unexpected endpoint or stream flag");
                    if (!sse)
                    {
                        if (chat) await context.Response.WriteAsJsonAsync(new
                            { choices = new[] { new { message = new { content = prefixed, reasoning_content = "hidden" } } } });
                        else await context.Response.WriteAsJsonAsync(new { output = new[] { new { type = "message",
                            content = new[] { new { type = "reasoning_text", text = "hidden" }, new { type = "output_text", text = prefixed } } } } });
                        return;
                    }
                    if (chat)
                    {
                        await Event(context, new { choices = new[] { new { index = 1, delta = new { content = "ignored" } } } });
                        await Event(context, new { choices = new[] { new { delta = new { reasoning_content = "hidden" } } } });
                    }
                    else await Event(context, new { type = "response.reasoning_summary_text.delta", delta = "hidden" });
                    foreach (string part in new[] { " \n<th", "ink>first", "</thi", "nk> ", "\r\n<th", "ink>second</think>\n" })
                        await Event(context, Delta(chat, part));
                    await Event(context, Delta(chat, "译"));
                    await Event(context, Delta(chat, "文。\n"));
                    await Event(context, Delta(chat, "正文 <think>literal</think>"));
                    await Event(context, Stop(chat));
                };
                var result = await Tutor.ExplainAsync(Local(mock, chat, stream), "Test.", default, previews.Add,
                    progress: p => stages.Add(p.Stage));
                Require(result == answer && previews.All(p => p.Length > 0 && answer.StartsWith(p, StringComparison.Ordinal)),
                    $"Leading reasoning escaped (chat={chat}, sse={sse}): previews={string.Join(" | ", previews)} final={result}");
                Require(sse ? previews.Take(2).SequenceEqual(["译", "译文。\n"]) &&
                    stages.SequenceEqual([ModelStage.Sending, ModelStage.StreamHeaders, ModelStage.Reasoning,
                        ModelStage.FirstText, ModelStage.Completed]) : previews.Count == 0 &&
                    stages.SequenceEqual([ModelStage.Sending, ModelStage.JsonHeaders, ModelStage.Completed]),
                    "Stream preview, reasoning isolation or header diagnostics");
            }
        }
        Require(requests == 4, "Reposted to negotiate response format");
        var model = Local(mock, chat);
        foreach (string tail in new[] { "", "[DONE]", """{"error":{"message":"private"}}""", "malformed",
            chat ? """{"choices":[{"finish_reason":"length"}]}""" : """{"type":"response.incomplete"}""" })
        {
            int before = requests;
            mock.Respond = async (context, _) =>
            {
                Interlocked.Increment(ref requests);
                await Event(context, Delta(chat, "partial"));
                if (tail.Length != 0) await context.Response.WriteAsync($"data: {tail}\n\n");
            };
            bool valid = chat && tail == "[DONE]";
            try
            {
                var result = await Tutor.ExplainAsync(model, "Test.", default);
                Require(valid && result == "partial", "Accepted a truncated stream");
            }
            catch (StudyException ex) { Require(!valid && !ex.Message.Contains("private"), "Leaked error or rejected DONE"); }
            Require(requests == before + 1, "Retried after a delta");
        }
        using var cancelled = new CancellationTokenSource();
        try
        {
            await Tutor.ExplainAsync(model, "Test.", cancelled.Token, _ => cancelled.Cancel());
            throw new InvalidOperationException("Ignored stream cancellation");
        }
        catch (OperationCanceledException) when (cancelled.IsCancellationRequested) { }
    }

    private static async Task SchedulingAsync()
    {
        var window = new KimiWindow();
        window.Throttle(0);
        window.RecordStart(0);
        window.RecordStart(1000);
        Require(window.NextStart(7000, true) == 60000 && window.NextStart(7000, false) == 7000, "Kimi manual reservation");
        window.RecordStart(7000);
        Require(window.NextStart(8000, false) == 60000 && window.NextStart(60000, true) == 61000
            && window.NextStart(61000, true) == 61000, "Kimi rolling window");
        window.RecordStart(299000);
        window.RecordStart(299500);
        Require(window.NextStart(299999, true) == 300000 && window.NextStart(300000, true) == 300000, "Kimi throttle expiry");
        var kimi = new ModelSettings { Provider = Provider.Catalog, PresetId = "moonshotai-cn",
            Address = ModelSettings.DefaultAddress(Provider.Catalog, "moonshotai-cn"), Model = "kimi-k3.2-flash",
            Chat = true, Key = Guid.NewGuid().ToString("N"), AllowText = true };
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new List<string>();
        int active = 0, peak = 0;
        Task<string> Submit(string name, bool background) =>
            StudyScheduler.RunAsync(kimi, background, default, null, async start =>
            {
                start();
                peak = Math.Max(peak, Interlocked.Increment(ref active));
                lock (order) order.Add(name);
                if (name == "follow1") await hold.Task;
                await Task.Delay(10);
                Interlocked.Decrement(ref active);
                return name;
            });
        var first = Submit("follow1", true);
        var next = Submit("follow2", true);
        var manual = Submit("study", false);
        hold.SetResult();
        await Task.WhenAll(first, next, manual).WaitAsync(TimeSpan.FromSeconds(2));
        Require(peak == 1 && order.SequenceEqual(["follow1", "study", "follow2"]), "Kimi priority inversion");
        Console.WriteLine($"PASS simulated Kimi peak={peak} order={string.Join(" -> ", order)}, 3 RPM, reserved manual slot and 5 min expiry");
    }

    private static async Task LimitsAsync(MockTutor mock)
    {
        using var date = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            { Content = new StringContent("""{"type":"tpm_limit","message":"private"}""") };
        date.Headers.RetryAfter = new(DateTimeOffset.UtcNow.AddSeconds(60));
        Require(await ModelLimit.ReadAsync(date, default) is ModelLimit { RetryAfter: > 55 and <= 60 } tpm
            && tpm.Message.Contains("Token") && !tpm.Message.Contains("private"), "HTTP date or private error");
        var model = Local(mock, true);
        int count = 0;
        foreach (var (status, code, expected) in new[] { (401, "", "API Key"), (402, "", "额度"), (429, "insufficient_quota", "额度"),
            (429, "exceeded_current_quota_error", "额度"), (429, "RPD", "当日") })
        {
            count = 0;
            mock.Respond = async (context, _) =>
            {
                Interlocked.Increment(ref count);
                context.Response.StatusCode = status;
                context.Response.Headers.RetryAfter = "1";
                await context.Response.WriteAsJsonAsync(new { error = new { code, message = "private" } });
            };
            try { await Tutor.ExplainAsync(model, "Test.", default); throw new InvalidOperationException("Accepted error"); }
            catch (StudyException ex) { Require(count == 1 && ex.Message.Contains(expected) && !ex.Message.Contains("private"), code); }
        }

        async Task Throttle(HttpContext context, string seconds)
        {
            Interlocked.Increment(ref count);
            context.Response.StatusCode = 429;
            context.Response.Headers.RetryAfter = seconds;
            await context.Response.WriteAsJsonAsync(new { error = new { type = "concurrent", message = "private" } });
        }
        foreach (bool background in new[] { false, true })
        {
            count = 0;
            var limited = Local(mock, true, key: Guid.NewGuid().ToString("N"));
            mock.Respond = (context, _) => Throttle(context, "1");
            try
            {
                if (background) await Tutor.ExtractAsync(limited, ["Test."], default);
                else await Tutor.ExplainAsync(limited, "Test.", default);
                throw new InvalidOperationException("Retry limit not applied");
            }
            catch (StudyException ex) { Require(count == (background ? 4 : 2) && ex.Message.Contains("并发"), "Retry count"); }
        }
        count = 0;
        var timer = Stopwatch.StartNew();
        mock.Respond = async (context, _) =>
        {
            if (count == 0) await Throttle(context, "53");
            else
            {
                Interlocked.Increment(ref count);
                await context.Response.WriteAsJsonAsync(new { choices = new[] { new { message = new { content = "恢复" } } } });
            }
        };
        var countdown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumed = Tutor.ExplainAsync(model, "Test.", default, progress: p =>
        {
            if (p.WaitStatus?.Contains("53 秒") == true) countdown.TrySetResult();
        });
        await countdown.Task.WaitAsync(TimeSpan.FromSeconds(3));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        bool waited = false;
        try
        {
            await Tutor.ExplainAsync(model, "Test.", stop.Token, progress: p =>
            {
                if (p.WaitStatus?.Contains("53 秒") == true) { waited = true; stop.Cancel(); }
            });
            throw new InvalidOperationException("Expected cooldown cancellation");
        }
        catch (OperationCanceledException) when (waited) { }
        Require(count == 1, "Cancelled wait resent");
        await Tutor.ExplainAsync(Local(mock, true, key: mock.Key), "Test.", default).WaitAsync(TimeSpan.FromSeconds(2));
        Require(!resumed.IsCompleted && count == 2, "Another account blocked or shared cooldown lost");
        var result = await resumed;
        Require(result == "恢复", "Retry returned unexpected content");
        Require(timer.Elapsed.TotalSeconds >= 53, $"Retry-After resumed early at {timer.Elapsed.TotalMilliseconds:F3} ms");
        Require(count == 3, $"Expected three requests across two accounts, got {count}");
        Console.WriteLine($"PASS 401/402/quota/daily x1, transient 429 foreground x2 / background x4; shared 53s recovery {timer.ElapsedMilliseconds} ms, cancelled waiter x0, independent account x1");
    }
}
