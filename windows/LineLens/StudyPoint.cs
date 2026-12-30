using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LineLens;

internal sealed record StudyPoint(int Index, string Kind, string Quote, string Meaning)
{
    public string Key { get; } = Regex.Replace(Quote.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();

    internal static string WithBoundaries(string pattern) => @"(?<![\p{L}\d])" + pattern + @"(?![\p{L}\d]|['’]\p{L})";

    internal static Match Match(string source, string quote) =>
        Regex.Match(source, WithBoundaries(Regex.Escape(quote)), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Preserve the exact source span. Only typography may differ, never words,
    // numbers or punctuation boundaries. A relaxed match must be unique.
    private static Match QuoteMatch(string source, string quote)
    {
        var exact = Match(source, quote);
        if (exact.Success && !(exact.Index > 1 && source[exact.Index - 1] is '\'' or '’' &&
            char.IsLetter(source[exact.Index - 2]))) return exact;
        if (!quote.Any(c => char.IsWhiteSpace(c) || c is '\'' or '’' or '-' or '‐' or '‑'))
            return System.Text.RegularExpressions.Match.Empty;
        var pattern = new StringBuilder(@"(?<![\p{L}\d])(?<!\p{L}['’])");
        bool space = false;
        foreach (char c in quote)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!space) pattern.Append(@"\p{Zs}+");
                space = true;
                continue;
            }
            space = false;
            pattern.Append(c switch
            {
                '\'' or '’' => "['’]",
                '-' or '‐' or '‑' => "[-‐‑]",
                _ => Regex.Escape(c.ToString())
            });
        }
        pattern.Append(@"(?![\p{L}\d]|['’]\p{L})");
        var regex = new Regex(pattern.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var match = regex.Match(source);
        return match.Success && !regex.IsMatch(source, match.Index + 1) ? match : System.Text.RegularExpressions.Match.Empty;
    }

    internal StudyPoint? Revalidate(string source)
    {
        var match = QuoteMatch(source, Quote);
        return match.Success ? new StudyPoint(Index, Kind, match.Value, Meaning) : null;
    }

    public static string? LocalHint(string text)
    {
        var phrase = Regex.Match(text, @"\b(?:call it a day|out of the blue|take .{1,24} for granted|keep an eye on|come up with|put up with|get away with|as (?:if|though)|even though|in spite of|end up|turns? out|figure out|run into|look forward to|make sure|shut down|deal with|on behalf of|in particular)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (phrase.Success && Match(text, phrase.Value).Success) return phrase.Value;
        return WordLookup.Candidates(text).Where(word => word.Length >= 8 && word.All(char.IsAsciiLetterLower) &&
            Regex.IsMatch(word, "(tion|sion|ance|ence|ment|ity|ous|ive|able|ible|ism|ology|ize|ness|ful|less|ically|isol)s?$"))
            .MaxBy(word => word.Length);
    }

    public static string? StreamHint(string partial, string source)
    {
        // Read only complete fields in the first object. Never combine a quote and index from different rows.
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(partial), isFinalBlock: false, default);
        string? quote = null;
        int? index = null;
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray ||
                !reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                string key = reader.GetString()!;
                if (!reader.Read()) break;
                if (key == "index")
                {
                    if (index != null || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var value))
                        return null;
                    index = value;
                }
                else if (reader.TokenType != JsonTokenType.String) return null;
                else if (key == "quote")
                {
                    if (quote != null) return null;
                    quote = reader.GetString()!.Trim();
                }
            }
        }
        catch (JsonException) { return null; }
        if (index != 0 || quote is not { Length: > 0 and <= 120 } || !quote.Any(char.IsAsciiLetter) ||
            quote.Any(char.IsControl)) return null;
        var match = QuoteMatch(source, quote);
        return match.Success ? match.Value : null;
    }

    public static IReadOnlyList<StudyPoint> Parse(string response, IReadOnlyList<string> captions) =>
        Parse(response, captions, out _);

    public static IReadOnlyList<StudyPoint> Parse(string response, IReadOnlyList<string> captions,
        out HashSet<int> unmatched)
    {
        var json = response.Trim();
        int start = json.IndexOf('\n');
        if (start > 0 && start < json.Length - 3 && json[..start].TrimEnd() is "```" or "```json"
            && json.EndsWith("```", StringComparison.Ordinal))
            json = json[(start + 1)..^3].Trim();
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var rows = document.RootElement;
            if (rows.ValueKind != JsonValueKind.Array) throw new JsonException();
            var points = new List<StudyPoint>();
            unmatched = [];
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object ||
                    !row.TryGetProperty("index", out var number) || number.ValueKind != JsonValueKind.Number ||
                    !number.TryGetInt32(out int index) || index < 0 || index >= captions.Count) continue;
                string Field(string key) => row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()!.Trim() : "";
                var kind = Field("kind");
                var quote = Field("quote");
                var meaning = Field("meaning");
                if (kind is not ("词汇" or "短语" or "句式") || quote.Length is 0 or > 120 ||
                    meaning.Length is 0 or > 32 || meaning.Any(char.IsControl) || !meaning.Any(char.IsLetter) ||
                    !quote.Any(char.IsAsciiLetter) || quote.Any(char.IsControl) ||
                    points.Count(p => p.Index == index) >= 2) continue;

                // Keep the source's spelling. Do not accept a substring inside a different word.
                var match = QuoteMatch(captions[index], quote);
                if (!match.Success)
                {
                    unmatched.Add(index);
                    continue;
                }
                var point = new StudyPoint(index, kind, match.Value, meaning);
                if (points.Any(p => p.Key == point.Key)) continue;
                points.Add(point);
                if (points.Count == 4) break;
            }
            if (rows.GetArrayLength() > 0 && points.Count == 0 && unmatched.Count == 0)
                throw new StudyException("提取结果格式不正确，未添加重点。");
            unmatched.ExceptWith(points.Select(point => point.Index));
            return points;
        }
        catch (JsonException) { throw new StudyException("提取格式异常，请重试。"); }
    }
}
