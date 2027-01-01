namespace LineLens;

internal sealed record StudyRequest(string Word = "", StudyTopic? Topic = null, int? WordIndex = null)
{
    public bool IsSentence => Word.Length == 0 && Topic == null;
    public string Focus => Topic is { Meaning.Length: 0 } ? Topic.Expression : Word;
    public string Action => Word.Length > 0 ? "查词" : Topic != null ? "切换重点" : "精读";
}

// A session belongs to one source, one context snapshot and one service.
// Both windows use it; only completed answers can become copyable or reusable.
internal sealed class StudySession(string source, string previous, ModelSettings? service)
{
    public bool Local => service == null;
    public bool Example { get; private init; }
    private StudyCard? phrase;
    public StudyCard? DisplayParent => Local ? phrase : Parent;
    private readonly Dictionary<(string Kind, string Expression, int? Index), StudyCard> details = [];
    private StudyCard? sentence;
    private bool sentenceComplete;
    private (StudyRequest Request, StudyCard? Card, bool Retry)? beforeLookup;
    public StudyRequest Request { get; private set; } = new();
    public StudyCard? Card { get; private set; }
    public bool Retry { get; private set; }
    public bool HasSentence => sentence != null;
    public bool CanRestore => beforeLookup.HasValue;
    public StudyCard? Parent => beforeLookup?.Card;
    public bool ParentPending => beforeLookup?.Retry == true;
    public WordLookup.Target? Selection => Request.WordIndex is int index ? new(Request.Word, index) : null;

    public static StudySession LocalSentence(string line, bool example = false)
    {
        var card = new StudyCard(example ? StudyLesson.Translation : "", [], null, []);
        return new(line, "", null) { Card = card, sentence = card, Example = example };
    }

    public bool LookupLocal(WordLookup.Target target)
    {
        if (!Local || sentence == null || !WordLookup.Tokens(source).Contains(target))
            throw new StudyException("原句已变化，请重新选择单词。");
        using var dictionary = new OfflineDictionary();
        var word = dictionary.Lookup(source, target, sentence.Translation);
        phrase = dictionary.Phrase(source, target, sentence.Translation);
        RememberParent();
        Request = new(target.Word, WordIndex: target.Index);
        Card = word ?? sentence;
        return word != null;
    }

    public static StudySession FromValidation(ModelSettings settings, StudyCard card)
    {
        var session = new StudySession(Tutor.Sample, "", settings)
            { Card = card, sentence = card, sentenceComplete = true };
        if (card.Selected is { } topic)
            session.details[session.Key(topic.Kind, topic.Expression, null)] = card;
        return session;
    }

    private (string, string, int?) Key(string kind, string expression, int? index)
    {
        if (kind == "词汇" && index == null)
        {
            var hits = WordLookup.Tokens(source).Where(t => t.Word.Equals(expression, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (hits.Length == 1) index = hits[0].Index;
        }
        return (kind, expression, index);
    }

    public bool Matches(string line, string context, ModelSettings settings) =>
        line == source && context == previous && service == settings;

    public void Restore()
    {
        if (beforeLookup is not { } saved) return;
        (Request, Card, Retry) = saved;
        phrase = null;
        beforeLookup = null;
    }

    private void RememberParent()
    {
        if (Request.Word.Length == 0 && Card != null)
            beforeLookup = (Request, Card, Retry);
    }

    private StudyCard? Pending() => Request.Word.Length == 0 && sentence != null
        ? sentence with { Selected = Request.Topic ?? sentence.Selected,
            Sections = !sentenceComplete && sentence.Selected == Request.Topic ? sentence.Sections : [] }
        : (Parent ?? sentence)?.Translation is { Length: > 0 } translation ? new(translation, [], null, []) : null;

    public void Interrupt(bool forLookup = false)
    {
        Retry = true;
        if (forLookup) RememberParent();
        if (Request.IsSentence && Card is { Topics.Count: > 0 })
            sentence = Card with { Sections = [] };
        Card = Pending();
    }

    private StudyCard Combine(StudyCard answer)
    {
        if (Request.IsSentence) return answer;
        var selected = answer.Selected!;
        if (Request.Topic == null)
            return answer with { Translation = (Parent ?? sentence)?.Translation ?? "", Topics = [selected] };
        var choices = sentence!.Topics.Select(t => t.Expression == selected.Expression ? selected : t).ToArray();
        return new(sentence.Translation, choices, selected, answer.Sections);
    }

    public async Task<bool> LoadAsync(StudyRequest request, CancellationToken token, Action<StudyCard?> changed,
        Action<string>? observeReply = null, Action<ModelProgress>? progress = null)
    {
        if (service == null) throw new InvalidOperationException("本地查词不使用模型。");
        token.ThrowIfCancellationRequested();
        if (request.Word.Length != 0)
        {
            var word = (request.WordIndex.HasValue ? WordLookup.Tokens(source) : WordLookup.Menu(source))
                .FirstOrDefault(t => t.Word == request.Word && (request.WordIndex == null || request.WordIndex == t.Index))
                ?? throw new StudyException("原句已变化，请重新选择单词。");
            request = request with { WordIndex = word.Index };
        }
        if (request.Topic != null && sentence?.Topics.Any(t =>
            t.Expression == request.Topic.Expression && t.Kind == request.Topic.Kind) != true)
            throw new StudyException("重点已变化，请重新选择。");
        if (request.Word.Length != 0 && !CanRestore) RememberParent();
        if (request.Word.Length == 0) beforeLookup = null;
        Request = request;
        Retry = false;
        var key = Key(request.Topic?.Kind ?? "词汇", request.Topic?.Expression ?? request.Word, request.WordIndex);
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
        var parent = Selection is { } wordTarget && Parent?.Selected is { } expression &&
            WordLookup.Hits(source, expression).Any(hit => hit.Target == wordTarget) ? expression : null;
        StudyCard? Parse(string text, bool streaming) =>
            StudyCard.Parse(text, source, streaming, focus, target);
        var answer = await Tutor.ExplainAsync(service, source, token, partial =>
        {
            if (token.IsCancellationRequested || Parse(partial, true) is not { } preview) return;
            if (request.Topic != null && preview.Sections.Count == 0) return;
            Card = Combine(preview);
            changed(Card);
        }, focus, previous, topic: target ?? parent, progress: progress, wordIndex: request.WordIndex);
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
        if (parsed.Selected is { } owner) details[Key(owner.Kind, owner.Expression, request.WordIndex)] = parsed;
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
