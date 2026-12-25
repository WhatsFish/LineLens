using System.Text.RegularExpressions;

namespace LineLens;

internal sealed record StudyTopic(string Kind, string Expression, string Meaning)
{
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly (string Pattern, string Label, string Meaning)[] Frames =
    [
        (@"consult(?:s|ed|ing)? on", "consult on", "就……提供咨询"),
        ("not long on", "not long on", "缺乏……；不擅长……"),
        (@"speciali[sz](?:e|es|ed|ing) in", "specialize in", "专攻……"),
        (@"rel(?:y|ies|ied|ying) on", "rely on", "依靠……"),
        (@"depend(?:s|ed|ing)? on", "depend on", "取决于……"),
        (@"focus(?:es|ed|ing)? on", "focus on", "专注于……")
    ];

    public string Label { get; init; } = Expression;

    public static string? ObjectHint(string source)
    {
        var match = Regex.Match(source,
            @"\b(?:love|like|enjoy|prefer)s?\s+(?:a|an|the)\s+(?:(?:good|nice|great|little|big)\s+)?([a-z]{5,})(?=\s*[.!?,;:]|\s*$)", IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static IEnumerable<StudyTopic> Phrases(string source)
    {
        foreach (var (pattern, label, meaning) in Frames)
        {
            var frame = Regex.Match(source, @"\b" + pattern + @"\b", IgnoreCase);
            if (frame.Success) yield return new("短语", frame.Value, meaning) { Label = label };
        }
    }

    public static StudyTopic? Ground(string source, string kind, string expression, string meaning)
    {
        if (expression.Length is 0 or > 120 || !expression.Any(char.IsAsciiLetter)) return null;
        var match = StudyPoint.Match(source, expression);
        if (!match.Success)
        {
            var frame = Phrases(source).FirstOrDefault(p => p.Label.Equals(expression, StringComparison.OrdinalIgnoreCase));
            return frame == null ? null : frame with { Meaning = meaning };
        }
        expression = match.Value;
        if (kind is "短语" or "搭配")
        {
            if (!expression.Any(char.IsWhiteSpace)) kind = "词汇";
            else if (Phrases(expression).FirstOrDefault(p => expression.StartsWith(p.Expression, StringComparison.Ordinal)) is { } phrase)
                return phrase.Expression == expression ? phrase with { Meaning = meaning } : phrase;
        }
        return new(kind, expression, meaning);
    }

    private static string Key(string expression)
    {
        var words = Regex.Replace(expression.ToLowerInvariant(), @"[^\p{L}\d]+", " ").Trim();
        return Regex.Replace(words, @"^(?:(?:to|in|on|at|from|for|with|of) )?(?:a |an |the |some )?(?:(?:west|east|north|south) side )?", "");
    }

    // Never re-rank the owner of the initial detail. Prefer different constructions
    // before filling any remaining slots in model order.
    public static IReadOnlyList<StudyTopic> Select(string source, List<StudyTopic> topics)
    {
        if (topics.Count == 0) return [];
        var primary = topics[0];
        var selected = new List<StudyTopic> { primary };
        var seen = new HashSet<string> { Key(primary.Expression) };
        void Add(StudyTopic topic)
        {
            if (selected.Count == 4) return;
            string key = Key(topic.Expression);
            if (key.Length != 0 && seen.Add(key)) selected.Add(topic);
        }
        void Offer(StudyTopic extra)
        {
            if (StudyPoint.Match(primary.Expression, extra.Expression).Success) return;
            Add(topics.FirstOrDefault(t => t.Expression == extra.Expression) ?? extra);
        }
        void Word(string word)
        {
            if (WordLookup.Candidates(source).Contains(word)) Offer(new("词汇", word, ""));
        }

        var hint = ObjectHint(source);
        if (hint != null) Word(hint);
        foreach (var frame in Phrases(source))
        {
            Offer(frame);
            var tail = Regex.Match(source, @"\b" + Regex.Escape(frame.Expression) + @"\s+([a-z]{6,})\s*[.!?,;]?$", IgnoreCase);
            if (tail.Success) Word(tail.Groups[1].Value);
        }
        if (topics.Count == 1 && primary.Kind == "搭配")
        {
            var subject = Regex.Match(source, @"\b(?:my|your|his|her|our|their)\s+([a-z]{6,})\s+(?:needs|wants|has|is)\b", IgnoreCase);
            if (subject.Success) Word(subject.Groups[1].Value);
        }
        var quantity = Regex.Match(source,
            @"\b(?:a few|a couple of|several|one|two|three|\d+)\s+(ounces?|pounds?|cups?|grams?|liters?|litres?|pieces?|slices?|drops?|spoonfuls?)\s+of\b", IgnoreCase);
        if (quantity.Success) Offer(new("搭配", quantity.Value, "数量 + 单位 + of，表示某物的量"));
        var request = Regex.Match(source,
            @"\b(?:I(?:['’]m| am)?\s+)?(ask(?:s|ed|ing)?|want(?:s|ed)?)\s+(?:you|him|her|us|them|me)\s+to\b(?=\s+[a-z])", IgnoreCase);
        if (request.Success) Offer(new("句式", request.Value,
            request.Groups[1].Value.StartsWith("ask", StringComparison.OrdinalIgnoreCase) ? "请某人做某事" : "希望某人做某事"));
        var particle = Regex.Match(source, @"\b(?:shak(?:e|es|ing)|shook|shaken)\s+up\b", IgnoreCase);
        if (particle.Success && !topics.Any(t => StudyPoint.Match(t.Expression, particle.Value).Success))
            Offer(new("短语", particle.Value, "使不安；扰乱"));

        bool Useful(StudyTopic topic)
        {
            string text = topic.Expression;
            if (topic.Kind == "语境" || text == source.TrimEnd('.', ',', '!', '?', ';', ':')) return false;
            if (hint == primary.Expression && (ObjectHint(text) != null ||
                Regex.IsMatch(Key(text), @"^(?:good|nice|great|little|big) " + Regex.Escape(hint) + "$", IgnoreCase))) return false;
            if (Regex.IsMatch(text, @"^the (?:two|three|four|five) of (?:us|them|you)$", IgnoreCase)) return false;
            if (topics.Any(t => t.Expression.Length < text.Length && Key(t.Expression) == Key(text))) return false;
            if (topic.Kind == "词汇" && topics.Any(t =>
                t.Kind == "短语" && StudyPoint.Match(t.Expression, text).Success ||
                t.Kind == "搭配" && Regex.IsMatch(t.Expression, "^" + Regex.Escape(text) + " (?:a|an|the|some) ", IgnoreCase)))
                return false;
            if (quantity.Success && StudyPoint.Match(text, quantity.Groups[1].Value).Success) return false;
            if (request.Success && StudyPoint.Match(text, request.Groups[1].Value).Success && StudyPoint.Match(text, "to").Success)
                return false;
            return true;
        }
        var candidates = topics.Skip(1).Where(Useful).ToArray();
        foreach (var topic in candidates)
            if (!selected.Any(t => t.Kind == topic.Kind)) Add(topic);
        foreach (var topic in candidates) Add(topic);
        return selected;
    }
}
