using System.Text.RegularExpressions;
using System.Windows;

namespace LineLens;

internal readonly record struct Row(string Text, Rect Box, bool Outlined = false)
{
    public double X => Box.X + Box.Width / 2;
    public double Y => Box.Y + Box.Height / 2;
}

internal static class Subtitles
{
    private static bool IsHan(char c) => c is >= '\u3400' and <= '\u9fff';

    public static bool IsChineseRow(string text) => text.Count(IsHan) * 4 > text.Count(char.IsLetter);

    public static string EnglishRow(string raw)
    {
        if (raw.Any(IsHan)) return "";
        var words = raw.Replace("¿", "").Replace("¡", "")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var text = string.Join(" ", words.Where(word =>
        {
            var letters = word.Where(char.IsLetter).ToArray();
            if (letters.Length == 0) return true;
            var unusual = word.Count(c => !char.IsAscii(c) && !char.IsPunctuation(c));
            var noise = word.Count("±‡†§¤¦¥#=+^~{}<>".Contains);
            var mixed = letters.Zip(letters.Skip(1)).Count(p => char.IsLower(p.First) && char.IsUpper(p.Second));
            return unusual + noise < 3 && !(mixed >= 2 && (noise > 0 || word.Any(char.IsDigit)));
        }));
        return Regex.IsMatch(text, "[A-Za-z]{2,}") ? text : "";
    }

    private static bool IsPageText(string text, string title)
    {
        if (text.Contains(" | ") || text.Contains('｜')) return true;
        if (Regex.IsMatch(text,
            @"^(subscribe|share|download|comments|autoplay|settings|watch later|like|save|sign in|full screen|subtitles/cc|skip ad|youtube|bilibili)$|\d+:\d+\s*/",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return true;
        static string Normalize(string s) => Regex.Replace(s, @"[^\p{L}\p{N}]+", " ").Trim();
        var words = Normalize(text);
        return words.Count(c => c == ' ') >= 3 && Normalize(title).Contains(words, StringComparison.OrdinalIgnoreCase);
    }

    public static string Select(IEnumerable<Row> rows, int width, int height, string title, bool web = false)
    {
        // A recommendation rail shifts the player's center to about one third of the window.
        double Offset(Row row)
        {
            double x = row.X / width, centered = Math.Abs(x - 0.5);
            if (web) return Math.Min(centered, Math.Abs(x - 0.34));
            return row.Outlined ? Math.Min(centered, Math.Abs(x - 0.41)) : centered;
        }

        // Keep the same minimum glyph height (~1.3% of the full frame) in both cropped bands.
        double minHeight = height * (web ? 0.016 : 0.033);
        var clean = rows
            .Where(row => row.Box.Height >= minHeight)
            .Select(row => row with { Text = EnglishRow(row.Text) })
            .Where(row => row.Text.Length > 0 && !IsPageText(row.Text, title));
        var candidates = (web ? clean : JoinFragments(clean))
            .Where(row => Offset(row) < (web ? 0.105 : 0.16) && !IsPageText(row.Text, title))
            .OrderByDescending(row => Math.Min(row.Box.Height / height, 0.16)
                + row.Y / height * 0.06 - Offset(row))
            .ToArray();
        if (candidates.Length == 0) return "";

        var best = candidates[0];
        var group = candidates.Where(row =>
            Math.Abs(row.Y - best.Y) < best.Box.Height * 2.2 &&
            Math.Abs(row.X - best.X) < width * 0.095 &&
            Math.Abs(row.Box.Height - best.Box.Height) < best.Box.Height * 0.55);
        return string.Join(" ", group.Take(2).OrderBy(row => row.Y).Select(row => row.Text));
    }

    // A short lead-in can be a separate OCR line outside the center gate.
    // Reconstruct only neighbors on one baseline, before scoring the combined row.
    private static List<Row> JoinFragments(IEnumerable<Row> rows)
    {
        var joined = new List<Row>();
        foreach (var right in rows.OrderBy(row => row.Box.Left))
        {
            int index = joined.FindLastIndex(left =>
            {
                double height = Math.Max(left.Box.Height, right.Box.Height);
                double gap = right.Box.Left - left.Box.Right;
                return gap >= 0 && gap <= height * 1.2 && Math.Abs(left.Y - right.Y) <= height * 0.25
                    && Math.Min(left.Box.Height, right.Box.Height) >= height * 0.65;
            });
            if (index < 0) joined.Add(right);
            else
            {
                var left = joined[index];
                joined[index] = new Row($"{left.Text} {right.Text}", Rect.Union(left.Box, right.Box), left.Outlined);
            }
        }
        return joined;
    }
}
