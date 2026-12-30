using System.Text.Json;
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
                    && body.TryGetProperty("reasoning_effort", out var effort) == (fast && preset.Id == "moonshotai-cn")
                    && (effort.ValueKind == JsonValueKind.Undefined || effort.GetString() == "low"), preset.Id);
            }
        }
        using var terra = JsonDocument.Parse(Tutor.RequestBody(ModelSettings.Magpie("copilot/gpt-6.1-terra"), "test"));
        Require(terra.RootElement.GetProperty("reasoning").GetProperty("effort").GetString() == "low", "Magpie fast mode");
        await using var mock = new MockTutor();
        await mock.StartAsync();
        foreach (bool chat in new[] { true, false }) await ProtocolAsync(mock, chat);
        Console.WriteLine("PASS loopback Chat and Responses: SSE, JSON, first line, private reasoning, errors and cancellation");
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
        const string answer = "译文。\n正文";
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
                            { choices = new[] { new { message = new { content = answer, reasoning_content = "hidden" } } } });
                        else await context.Response.WriteAsJsonAsync(new { output = new[] { new { type = "message",
                            content = new[] { new { type = "reasoning_text", text = "hidden" }, new { type = "output_text", text = answer } } } } });
                        return;
                    }
                    if (chat)
                    {
                        await Event(context, new { choices = new[] { new { index = 1, delta = new { content = "ignored" } } } });
                        await Event(context, new { choices = new[] { new { delta = new { reasoning_content = "hidden" } } } });
                    }
                    else await Event(context, new { type = "response.reasoning_summary_text.delta", delta = "hidden" });
                    await Event(context, Delta(chat, "译"));
                    await Event(context, Delta(chat, "文。\n"));
                    await Event(context, Delta(chat, "正文"));
                    await Event(context, Stop(chat));
                };
                var result = await Tutor.ExplainAsync(Local(mock, chat, stream), "Test.", default, previews.Add,
                    progress: p => stages.Add(p.Stage));
                Require(result == answer && (sse ? previews.Take(2).SequenceEqual(["译", "译文。\n"]) &&
                    stages.SequenceEqual([ModelStage.Sending, ModelStage.StreamHeaders, ModelStage.Reasoning,
                        ModelStage.FirstText, ModelStage.Completed]) : previews.Count == 0 &&
                    stages.SequenceEqual([ModelStage.Sending, ModelStage.JsonHeaders, ModelStage.Completed])),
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
}
