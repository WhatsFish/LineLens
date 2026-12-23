using System.Text.RegularExpressions;
using System.Windows;

namespace LineLens;

internal readonly record struct Row(string Text, Rect Box)
{
    public double X => Box.X + Box.Width / 2;
    public double Y => Box.Y + Box.Height / 2;
}

internal static class Subtitles
{
    public static bool HasHan(string text) => Regex.IsMatch(text, @"[\u3400-\u9fff]");

    public static string EnglishRow(string raw)
    {
        if (HasHan(raw)) return "";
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

    public static string Select(IEnumerable<Row> rows, int width, int height, string title)
    {
        var candidates = rows
            .Where(row => Math.Abs(row.X / width - 0.5) < 0.16 && row.Box.Height >= height * 0.033)
            .Select(row => row with { Text = EnglishRow(row.Text) })
            .Where(row => row.Text.Length > 0 && !IsPageText(row.Text, title))
            .OrderByDescending(row => Math.Min(row.Box.Height / height, 0.16)
                + row.Y / height * 0.06 - Math.Abs(row.X / width - 0.5))
            .ToArray();
        if (candidates.Length == 0) return "";

        var best = candidates[0];
        var group = candidates.Where(row =>
            Math.Abs(row.Y - best.Y) < best.Box.Height * 2.2 &&
            Math.Abs(row.X - best.X) < width * 0.095 &&
            Math.Abs(row.Box.Height - best.Box.Height) < best.Box.Height * 0.55);
        return string.Join(" ", group.Take(2).OrderBy(row => row.Y).Select(row => row.Text));
    }
}
