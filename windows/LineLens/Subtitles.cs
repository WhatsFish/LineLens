using System.Text.RegularExpressions;
using System.Windows;

namespace LineLens;

internal readonly record struct Row(string Text, Rect Box, bool Outlined = false)
{
    public double X => Box.X + Box.Width / 2;
    public double Y => Box.Y + Box.Height / 2;
    public Row InFrame(int bandTop) => this with { Box = Rect.Offset(Box, 0, bandTop) };
}

internal static class Subtitles
{
    private static bool IsHan(char c) => c is >= '\u3400' and <= '\u9fff';

    public static bool IsChineseRow(string text) => text.Count(IsHan) * 4 > text.Count(char.IsLetter);

    public static string EnglishRow(string raw)
    {
        if (raw.Any(IsHan))
        {
            // Low-resolution bilingual rows can share a box. Keep only a distinct English line.
            var lines = raw.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length != 2 || lines.Count(line => line.Any(IsHan)) != 1) return "";
            raw = lines.Single(line => !line.Any(IsHan));
        }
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
        if (!Regex.IsMatch(text, "[A-Za-z]['’]?[A-Za-z]")) return "";
        if (Regex.IsMatch(text, @"^\p{P}*[A-Z]{2,5}\d{0,2}\s*[-–—]\s*\d{2,5}[A-Z]?\p{P}*$")) return "";
        return text;
    }

    private static string Normalize(string s) => Regex.Replace(s, @"[^\p{L}\p{N}]+", " ").Trim();

    private static bool IsPageText(string text, string title)
    {
        if (text.Contains(" | ") || text.Contains('｜')) return true;
        if (Regex.IsMatch(text, @"^(?:[\d.,]+\s*[KMB]?\s+(?:views|subscribers|likes)\b|up next$|recommended for you$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return true;
        if (Regex.IsMatch(text,
            @"^(subscribe|share|download|comments|autoplay|settings|watch later|like|save|sign in|full screen|subtitles/cc|skip ad|youtube|bilibili)$|\d+:\d+\s*/",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return true;
        var words = Normalize(text);
        return words.Count(c => c == ' ') >= 3 && Normalize(title).Contains(words, StringComparison.OrdinalIgnoreCase);
    }

    private static double WebBottom(IEnumerable<Row> rows, int width, int height, string title)
    {
        var page = Normalize(title);
        double bottom = height;
        foreach (var row in rows)
        {
            if (row.Y < height * 0.4 || row.Box.Left >= width * 0.32) continue;
            string words = Normalize(row.Text);
            bool heading = row.Box.Left < width * 0.18 && words.Count(c => c == ' ') >= 2 &&
                page.Contains(words, StringComparison.OrdinalIgnoreCase);
            if (heading || Regex.IsMatch(row.Text, @"\d+:\d{2}\s*/\s*\d+:\d{2}"))
                bottom = Math.Min(bottom, row.Box.Top);
        }
        return bottom;
    }

    public static string Select(IEnumerable<Row> rows, int width, int height, string title, bool web = false,
        IEnumerable<Row>? landmarks = null)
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
        double bottom = web ? WebBottom(landmarks ?? rows, width, height, title) : height;
        var clean = rows
            .Where(row => row.Box.Height >= minHeight && (!web || row.Y < bottom))
            .Select(row => row with { Text = EnglishRow(row.Text) })
            .Where(row => row.Text.Length > 0 && !IsPageText(row.Text, title));
        var valid = JoinFragments(clean);
        var candidates = valid
            .Where(row => Offset(row) < (web ? 0.105 : 0.16) && !IsPageText(row.Text, title))
            .OrderByDescending(row => Math.Min(row.Box.Height / height, 0.16)
                + row.Y / height * 0.06 - Offset(row))
            .ToArray();
        if (candidates.Length == 0) return "";

        var best = candidates[0];
        bool Aligned(Row row)
        {
            double scale = Math.Max(row.Box.Height, best.Box.Height);
            return web && Math.Abs(row.Box.Left - best.Box.Left) < width * 0.014 &&
                Math.Abs(row.Y - best.Y) / scale is >= 0.62 and <= 1.65 &&
                Math.Min(row.Box.Height, best.Box.Height) >= scale * 0.55;
        }
        var group = candidates.Where(row => Math.Abs(row.Y - best.Y) < best.Box.Height * 2.2 &&
            Math.Abs(row.X - best.X) < width * 0.095 && Math.Abs(row.Box.Height - best.Box.Height) < best.Box.Height * 0.55);
        return string.Join(" ", group.Concat(valid.Where(Aligned)).Distinct().Take(2).OrderBy(row => row.Y).Select(row => row.Text));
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
