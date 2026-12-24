using System.Text.Json;
using System.Text.RegularExpressions;

namespace LineLens;

internal sealed record StudyPoint(int Index, string Kind, string Quote, string Meaning)
{
    public string Key { get; } = Regex.Replace(Quote.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();

    public static IReadOnlyList<StudyPoint> Parse(string response, IReadOnlyList<string> captions)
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
                var match = Regex.Match(captions[index], @"(?<![\p{L}\d])" + Regex.Escape(quote) + @"(?![\p{L}\d]|['’]\p{L})",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!match.Success) continue;
                var point = new StudyPoint(index, kind, match.Value, meaning);
                if (points.Any(p => p.Key == point.Key)) continue;
                points.Add(point);
                if (points.Count == 4) break;
            }
            if (rows.GetArrayLength() > 0 && points.Count == 0)
                throw new StudyException("提取结果未匹配到原句，请重试。");
            return points;
        }
        catch (JsonException) { throw new StudyException("提取格式异常，请重试。"); }
    }
}
