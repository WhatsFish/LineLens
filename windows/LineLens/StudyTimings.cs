using System.Diagnostics;

namespace LineLens;

internal enum ModelStage { Waiting, Sending, StreamHeaders, JsonHeaders, Reasoning, FirstText, Completed }

internal readonly record struct ModelProgress(ModelStage Stage, string? WaitStatus = null);

internal sealed class StudyTimings
{
    private readonly List<string> entries = [];
    private readonly Stopwatch clock = new();
    private readonly List<string> stages = [];
    private string action = "";
    private bool translation, topic, detail;

    public IReadOnlyList<string> Entries => entries;

    public void Begin(StudyRequest request, bool capture, bool chat)
    {
        action = (capture ? "截图精读" : request.Action) + (chat ? " · Chat" : " · Responses");
        stages.Clear();
        translation = topic = detail = false;
        clock.Restart();
    }

    public void Observe(StudyRequest request, StudyCard? card)
    {
        if (!clock.IsRunning || card == null) return;
        var ms = clock.ElapsedMilliseconds;
        if (request.IsSentence && !translation && card.Translation.Length > 0)
        {
            stages.Add($"首译 {ms} ms");
            translation = true;
        }
        if (request.Topic == null && !topic && card.Selected != null)
        {
            stages.Add($"首个重点 {ms} ms");
            topic = true;
        }
        if (!detail && card.Sections.Any(s => s.Title != "音标与词性"))
        {
            stages.Add($"首段详解 {ms} ms");
            detail = true;
        }
    }

    public void Observe(ModelProgress progress)
    {
        if (!clock.IsRunning) return;
        string? stage = progress.Stage switch
        {
            ModelStage.Sending => "发出请求",
            ModelStage.StreamHeaders => "响应头（流式）",
            ModelStage.JsonHeaders => "响应头（整包）",
            ModelStage.Reasoning => "首段推理",
            ModelStage.FirstText => "首段正文",
            ModelStage.Completed => "完整响应",
            _ => null
        };
        if (stage != null) stages.Add($"{stage} {clock.ElapsedMilliseconds} ms");
    }

    public void Finish(string status, bool reused = false)
    {
        if (!clock.IsRunning) return;
        clock.Stop();
        if (reused) stages.Clear();
        stages.Add($"{status} {clock.ElapsedMilliseconds} ms");
        entries.Insert(0, $"{action}\n{string.Join(" · ", stages).Replace(" ms", "\u00a0ms")}");
        if (entries.Count > 10) entries.RemoveAt(10);
    }
}
