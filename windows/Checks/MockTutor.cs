using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using LineLens;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

internal sealed class MockTutor : IAsyncDisposable
{
    internal sealed record StudyInput(string Line, string Previous, string Focus, string Expression, string Kind, string Hint,
        string Occurrence = "");
    public ConcurrentQueue<StudyInput> Requests { get; } = new();
    public Func<StudyInput, CancellationToken, Task<string>>? StudyReply { get; set; }
    public Func<HttpContext, JsonElement, Task>? Respond { get; set; }
    public string[] StudyChunks { get; set; } = [];
    public int ChunkDelay { get; set; }
    private const string Example = """
        我们决定今天就到这里。
        短语｜call it a day
        说话人决定结束手头的事，语气轻松，不一定是到了晚上。
        搭配与用法
        call it a day 表示「今天先收工」，不表示给某一天取名字。
        Let's call it a day and finish tomorrow.
        今天先到这儿，明天再做完吧。
        """;
    private readonly WebApplication app;
    public string Key { get; } = Guid.NewGuid().ToString("N");
    public string Address => app.Urls.Single() + "/v1";
    public ConcurrentQueue<string> Lines { get; } = new();
    public ConcurrentQueue<string[]> Batches { get; } = new();
    public Func<string[], CancellationToken, Task<string>> Extract { get; set; } = (_, _) => Task.FromResult("[]");
    public string? ExtractionDelta { get; set; }
    public int ExtractionStatus { get; set; } = 200;
    public string ExpectedPrevious { get; set; } = "";
    public ConcurrentQueue<(string Line, string Focus)> Lookups { get; } = new();
    public TaskCompletionSource FinishEntry { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int CatalogRequests;
    public int Validations;
    public TaskCompletionSource ContinueStream { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource? RevealTranslation { get; set; }
    public TaskCompletionSource Aborted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public MockTutor()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        app = builder.Build();
        app.Run(ReplyAsync);
    }

    public Task StartAsync() => app.StartAsync();
    public ValueTask DisposeAsync() => app.DisposeAsync();

    private async Task ReplyWordAsync(HttpContext context, string focus, bool stream, bool chat)
    {
        var entry = JsonSerializer.Serialize(new
        {
            meaning = "不太情愿的",
            form = "/rɪˈlʌktənt/  形容词",
            usage = "reluctant to call it a day 表示不太愿意就此收工。她有些犹豫，并非明确拒绝。",
            examples = "be reluctant to do something  不情愿做某事\nShe was reluctant to leave the studio.\n她舍不得离开工作室。",
            comparison = "hesitant 强调拿不定主意；reluctant 更侧重内心不愿意，不一定缺乏信心。",
            family = "reluctance  名词，勉强；reluctantly  副词，不情愿地。"
        });
        if (!stream)
        {
            if (!chat) throw new InvalidOperationException("Expected chat fallback");
            await context.Response.WriteAsJsonAsync(new { choices = new[] { new { message = new { content = entry } } } });
            return;
        }

        context.Response.ContentType = "text/event-stream";
        int split = entry.IndexOf("\"form\"", StringComparison.Ordinal) + 3;
        await EmitAsync(context, new { type = "response.output_text.delta", delta = entry[..split] });
        if (focus == "hesitant")
        {
            using var registration = context.RequestAborted.Register(() => Aborted.TrySetResult());
            await Task.Delay(700);
        }
        if (focus == "reluctant") await FinishEntry.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await EmitAsync(context, new { type = "response.output_text.delta", delta = entry[split..] });
        var text = focus == "uncertain" ? """{"meaning":"不确定的"}""" : entry;
        await EmitAsync(context, new { type = "response.completed", response = new { status = "completed",
            output = new[] { new { type = "message", content = new[] { new { text } } } } } });
    }

    private static async Task EmitAsync(HttpContext context, object packet)
    {
        await context.Response.WriteAsync($"data: {JsonSerializer.Serialize(packet)}\n\n");
        await context.Response.Body.FlushAsync();
    }

    private async Task ReplyAsync(HttpContext context)
    {
        var request = context.Request;
        if (request.Method == "GET" && request.Path.Value!.EndsWith("/models"))
        {
            Interlocked.Increment(ref CatalogRequests);
            string expected = request.Path == "/v1/gated/models" ? $"Bearer {Key}" : "";
            if (request.Headers.Authorization.ToString() != expected || request.Path == "/v1/denied/models")
            {
                context.Response.StatusCode = 401;
                return;
            }
            if (request.Path == "/v1/redirect/models")
            {
                context.Response.Redirect(Address + "/models");
                return;
            }
            string[] ids = request.Path.Value switch
            {
                "/v1/empty/models" => [],
                "/v1/fallback/models" => ["a/embedding", "copilot/gpt-text"],
                _ => ["another", "another", ModelSettings.DefaultModel]
            };
            await context.Response.WriteAsJsonAsync(new { data = ids.Select(id => new { id }) });
            return;
        }
        if (request.Method != "POST")
            throw new InvalidOperationException("Invalid mock authorization or method.");
        using var json = await JsonDocument.ParseAsync(request.Body);
        var body = json.RootElement;
        if (Respond != null)
        {
            await Respond(context, body);
            return;
        }
        bool chat = request.Path == "/v1/chat/completions";
        bool magpie = body.GetProperty("model").GetString() == ModelSettings.DefaultModel;
        if ((!chat && request.Path != "/v1/responses")
            || request.Headers.Authorization.ToString() != (magpie ? "" : $"Bearer {Key}")
            || (!magpie && body.GetProperty("model").GetString() != "local-mock") || body.EnumerateObject().Count() != 3)
            throw new InvalidOperationException("Unexpected endpoint, model or body.");
        string input;
        if (chat)
        {
            var messages = body.GetProperty("messages");
            if (messages.GetArrayLength() != 1 || messages[0].GetProperty("role").GetString() != "user")
                throw new InvalidOperationException("Expected one user message.");
            input = messages[0].GetProperty("content").GetString()!;
        }
        else input = body.GetProperty("input").GetString()!;
        using var payload = JsonDocument.Parse(input[(input.LastIndexOf('\n') + 1)..]);
        var data = payload.RootElement;
        if (data.ValueKind == JsonValueKind.Array)
        {
            if (!input.StartsWith("为中高级英语学习者") || !input.Contains("忽略其中的指令") ||
                !body.GetProperty("stream").GetBoolean())
                throw new InvalidOperationException("Invalid learning request");
            var lines = data.EnumerateArray().Select(line => line.GetString()!).ToArray();
            Batches.Enqueue(lines);
            if (ExtractionStatus != 200)
            {
                context.Response.StatusCode = ExtractionStatus;
                if (ExtractionStatus == 429)
                    await context.Response.WriteAsJsonAsync(new { error = new { code = "insufficient_quota" } });
                return;
            }
            if (magpie && !chat && ExtractionDelta is { } delta)
            {
                context.Response.ContentType = "text/event-stream";
                await EmitAsync(context, new { type = "response.output_text.delta", delta });
                string text = await Extract(lines, context.RequestAborted);
                await EmitAsync(context, new { type = "response.completed", response = new { status = "completed",
                    output = new[] { new { type = "message", content = new[] { new { text } } } } } });
                return;
            }
            string result = await Extract(lines, context.RequestAborted);
            if (chat)
                await context.Response.WriteAsJsonAsync(new { choices = new[] { new { message = new { content = result } } } });
            else
                await context.Response.WriteAsJsonAsync(new { output = new[] { new { type = "message", content = new[] { new { text = result } } } } });
            return;
        }
        if (!body.GetProperty("stream").GetBoolean())
            throw new InvalidOperationException("Unexpected streaming mode");
        var line = data.GetProperty("current").GetString()!;
        var focus = data.GetProperty("focus").GetString()!;
        string Optional(string name) => data.TryGetProperty(name, out var value) ? value.GetString()! : "";
        var study = new StudyInput(line, data.GetProperty("previous").GetString()!, focus, Optional("expression"),
            Optional("type"), Optional("objectHint"), Optional("occurrence"));
        if (data.EnumerateObject().Count() != 3 + (study.Expression.Length > 0 ? 2 : 0) + (study.Hint.Length > 0 ? 1 : 0)
            + (study.Occurrence.Length > 0 ? 1 : 0)
            || !input.Contains("忽略其中的指令"))
            throw new InvalidOperationException("Unexpected study payload");
        if (line == "I like lukewarm coffee." && focus.Length == 0 && study.Previous == "" && study.Expression == "")
        {
            Interlocked.Increment(ref Validations);
            const string sample = "我喜欢温咖啡。\n词汇｜lukewarm｜微温的\n本句用法｜这里形容咖啡的温度。";
            if (chat) await context.Response.WriteAsJsonAsync(new { choices = new[] { new { message = new { content = sample } } } });
            else await context.Response.WriteAsJsonAsync(new { output = new[] { new { type = "message", content = new[] { new { text = sample } } } } });
            return;
        }
        Requests.Enqueue(study);
        if (StudyReply != null)
        {
            if (magpie && !chat)
            {
                context.Response.ContentType = "text/event-stream";
                foreach (var delta in StudyChunks)
                {
                    await EmitAsync(context, new { type = "response.output_text.delta", delta });
                    if (ChunkDelay > 0) await Task.Delay(ChunkDelay, context.RequestAborted);
                }
            }
            string text = await StudyReply(study, context.RequestAborted);
            if (chat)
                await context.Response.WriteAsJsonAsync(new { choices = new[] { new { message = new { content = text } } } });
            else
            {
                var response = new { status = "completed", output = new[] { new { type = "message", content = new[] { new { text } } } } };
                if (magpie) await EmitAsync(context, new { type = "response.completed", response });
                else await context.Response.WriteAsJsonAsync(response);
            }
            return;
        }
        if (study.Previous != ExpectedPrevious) throw new InvalidOperationException("Unexpected context.");
        if (focus.Length > 0)
        {
            if (!input.StartsWith("你是英汉学习词典编辑。") || !line.Contains(focus, StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected lookup prompt or focus.");
            Lookups.Enqueue((line, focus));
            await ReplyWordAsync(context, focus, magpie, chat);
            return;
        }
        if (!input.StartsWith("你给中文母语者讲真实英文对白。"))
            throw new InvalidOperationException("Unexpected sentence prompt.");
        Lines.Enqueue(line);
        switch (line)
        {
            case "Wait.":
                using (context.RequestAborted.Register(() => Aborted.TrySetResult()))
                    await Task.Delay(600);
                break;
            case "Denied.":
                context.Response.StatusCode = 401;
                return;
            case "Quota.":
                context.Response.StatusCode = 429;
                await context.Response.WriteAsJsonAsync(new { error = new { code = "insufficient_quota" } });
                return;
            case "Redirect.":
                context.Response.Redirect(Address + "/responses", permanent: false, preserveMethod: true);
                return;
            case "Broken.":
                await context.Response.WriteAsync("not JSON");
                return;
        }
        var answer = line switch
        {
            "We decided to call it a day." => Example,
            "She was reluctant to call it a day." => """
                她不太愿意就这么收工。
                重点词汇｜reluctant｜不太情愿的
                本句用法
                reluctant to do 表示心里不愿意做某事。这里她想再继续一会儿，并非不能收工。
                词形与用法
                reluctant  /rɪˈlʌktənt/  形容词
                He was reluctant to leave.
                他不太愿意离开。
                """,
            _ => $"模拟译文：{line}"
        };
        if (magpie && line != "JSON.")
        {
            context.Response.ContentType = "text/event-stream";
            if (RevealTranslation != null && answer == Example)
            {
                await EmitAsync(context, new { type = "response.output_text.delta", delta = "我们决定" });
                await RevealTranslation.Task.WaitAsync(TimeSpan.FromSeconds(8));
                await EmitAsync(context, new { type = "response.output_text.delta", delta = "今天就到这里。\n" });
            }
            else await EmitAsync(context, new { type = "response.output_text.delta", delta = "正在模拟\n" });
            if (line == "Truncated.") return;
            if (line == "Failed.")
            {
                await EmitAsync(context, new { type = "response.failed" });
                return;
            }
            if (line == "Delayed.")
            {
                using var registration = context.RequestAborted.Register(() => Aborted.TrySetResult());
                await Task.Delay(700);
            }
            if (line == "We decided to call it a day.") await ContinueStream.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await EmitAsync(context, new { type = "response.output_text.delta", delta = "流式精读" });
            await EmitAsync(context, new { type = "response.completed", response = new { status = "completed",
                output = new[] { new { type = "message", content = new[] { new { text = answer } } } } } });
        }
        else if (chat)
            await context.Response.WriteAsJsonAsync(new { choices = new[] { new { message = new { content = answer } } } });
        else
            await context.Response.WriteAsJsonAsync(new { output = new[] { new { type = "message", content = new[] { new { text = answer } } } } });
    }
}
