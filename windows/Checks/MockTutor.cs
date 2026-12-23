using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

internal sealed class MockTutor : IAsyncDisposable
{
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

    private async Task ReplyAsync(HttpContext context)
    {
        var request = context.Request;
        if (request.Method != "POST" || request.Headers.Authorization != $"Bearer {Key}")
            throw new InvalidOperationException("Invalid mock authorization or method.");
        using var json = await JsonDocument.ParseAsync(request.Body);
        var body = json.RootElement;
        bool chat = request.Path == "/v1/chat/completions";
        if ((!chat && request.Path != "/v1/responses") || body.GetProperty("stream").GetBoolean()
            || body.GetProperty("model").GetString() != "local-mock" || body.EnumerateObject().Count() != 3)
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
        if (!input.StartsWith("你给中文母语者讲真实英文对白。") || data.EnumerateObject().Count() != 3
            || data.GetProperty("previous").GetString() != "" || data.GetProperty("focus").GetString() != "")
            throw new InvalidOperationException("Unexpected prompt or caption payload.");
        var line = data.GetProperty("current").GetString()!;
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
                return;
            case "Redirect.":
                context.Response.Redirect(Address + "/responses", permanent: false, preserveMethod: true);
                return;
            case "Broken.":
                await context.Response.WriteAsync("not JSON");
                return;
        }
        var answer = line == "We decided to call it a day." ? Example : $"模拟译文：{line}";
        if (chat)
            await context.Response.WriteAsJsonAsync(new { choices = new[] { new { message = new { content = answer } } } });
        else
            await context.Response.WriteAsJsonAsync(new { output = new[] { new { type = "message", content = new[] { new { text = answer } } } } });
    }
}
