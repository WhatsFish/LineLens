namespace LineLens;

internal sealed record StudyRequest(string Word = "", StudyTopic? Topic = null)
{
    public bool IsSentence => Word.Length == 0 && Topic == null;
    public string Focus => Topic is { Meaning.Length: 0 } ? Topic.Expression : Word;
    public string Action => Word.Length > 0 ? "查词" : Topic != null ? "切换重点" : "精读";
}

// A session belongs to one source, one context snapshot and one service.
// Both windows use it; only completed answers can become copyable or reusable.
internal sealed class StudySession(string source, string previous, ModelSettings service)
{
    private readonly Dictionary<(string Kind, string Expression), StudyCard> details = [];
    private StudyCard? sentence;
    private bool sentenceComplete;
    private (StudyRequest Request, StudyCard? Card, bool Retry)? beforeLookup;
    public StudyRequest Request { get; private set; } = new();
    public StudyCard? Card { get; private set; }
    public bool Retry { get; private set; }
    public bool HasSentence => sentence != null;
    public bool CanRestore => beforeLookup.HasValue;
    public bool Matches(string line, string context, ModelSettings settings) =>
        line == source && context == previous && service == settings;

    public void Restore()
    {
        if (beforeLookup is not { } saved) return;
        (Request, Card, Retry) = saved;
        beforeLookup = null;
    }

    private StudyCard? Pending() => Request.Word.Length == 0 && sentence != null
        ? sentence with { Selected = Request.Topic ?? sentence.Selected,
            Sections = !sentenceComplete && sentence.Selected == Request.Topic ? sentence.Sections : [] }
        : sentence?.Translation.Length > 0 ? new(sentence.Translation, [], null, []) : null;

    public void Interrupt()
    {
        Retry = true;
        if (Request.IsSentence && Card is { Topics.Count: > 0 })
            sentence = Card with { Sections = [] };
        Card = Pending();
    }

    private StudyCard Combine(StudyCard answer)
    {
        if (Request.IsSentence) return answer;
        var selected = answer.Selected!;
        if (Request.Topic == null)
            return answer with { Translation = sentence?.Translation ?? "", Topics = [selected] };
        var choices = sentence!.Topics.Select(t => t.Expression == selected.Expression ? selected : t).ToArray();
        return new(sentence.Translation, choices, selected, answer.Sections);
    }

    public async Task<bool> LoadAsync(StudyRequest request, CancellationToken token, Action<StudyCard?> changed,
        Action<string>? observeReply = null, Action<ModelProgress>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        if (request.Topic != null && sentence?.Topics.Any(t =>
            t.Expression == request.Topic.Expression && t.Kind == request.Topic.Kind) != true)
            throw new StudyException("重点已变化，请重新选择。");
        if (request.Word.Length != 0 && Request.Word.Length == 0 && sentence != null)
            beforeLookup = (Request, Card, Retry);
        if (request.Word.Length == 0) beforeLookup = null;
        Request = request;
        Retry = false;
        var key = (request.Topic?.Kind ?? "词汇", request.Topic?.Expression ?? request.Word);
        if (!request.IsSentence && details.TryGetValue(key, out var cached))
        {
            Card = Combine(cached);
            changed(Card);
            return true;
        }
        if (request.IsSentence && sentenceComplete)
        {
            Card = sentence;
            changed(Card);
            return true;
        }
        Card = Pending();
        changed(Card);
        string focus = request.Focus;
        var target = focus.Length > 0 ? null : request.Topic;
        StudyCard? Parse(string text, bool streaming) =>
            StudyCard.Parse(text, source, streaming, focus, target);
        var answer = await Tutor.ExplainAsync(service, source, token, partial =>
        {
            if (token.IsCancellationRequested || Parse(partial, true) is not { } preview) return;
            if (request.Topic != null && preview.Sections.Count == 0) return;
            Card = Combine(preview);
            changed(Card);
        }, focus, previous, target, progress: progress);
        token.ThrowIfCancellationRequested();
        observeReply?.Invoke(answer);
        var parsed = Parse(answer, false);
        if (parsed == null)
        {
            if (!request.IsSentence || StudyCard.HasTopicLine(answer))
            {
                if (request.IsSentence && answer.IndexOf('\n') is int end && end > 0 && !StudyCard.HasTopicLine(answer[..end]))
                    Card = sentence = new(answer[..end].Trim(), [], null, []);
                throw new StudyException("讲解未匹配所选重点，请重试。");
            }
            parsed = new("", [], null, [], answer);
        }
        if (parsed.Selected is { } selected && !parsed.HasExplanation())
        {
            if (!request.IsSentence)
                throw new StudyException($"模型未给出「{selected.Label}」的完整用法，请重试。");

            // Only the initial answer can trigger repair. Reuse the normal detail
            // path, so a second incomplete answer waits for an explicit retry.
            sentence = Card = parsed;
            changed(Card);
            token.ThrowIfCancellationRequested();
            await LoadAsync(new(Topic: selected), token, changed, observeReply, progress: progress);
            token.ThrowIfCancellationRequested();
            sentence = Card;
            sentenceComplete = true;
            return false;
        }
        if (parsed.Selected is { } owner) details[(owner.Kind, owner.Expression)] = parsed;
        Card = Combine(parsed);
        if (request.IsSentence)
        {
            sentence = Card;
            sentenceComplete = true;
        }
        changed(Card);
        return false;
    }
}
