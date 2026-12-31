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

    // A cast credit can touch the translation or the English baseline. Resolve the
    // pair before scoring English, so the credit cannot win or clip the mask.
    internal static bool RemoveCredits(List<Row> rows, IEnumerable<Row> translations, int width,
        int frameHeight, int bandTop)
    {
        var latin = rows.Where(r => r.Text.Any(char.IsAsciiLetter) && !r.Text.Any(IsHan)).ToArray();
        if (latin.Length == 0) return false;
        var han = translations.Where(r => IsChineseRow(r.Text)).ToArray();
        bool Aligned(Row a, Row b) => Math.Abs(a.X - b.X) < width * .075;
        bool IsCredit(Row row)
        {
            if (row.Box.Width > width * .36 || Math.Abs(row.X / width - .5) > .18 ||
                row.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 3 ||
                row.Text.Any(c => c is '.' or '?' or '!' or ',' or ':' || char.IsDigit(c))) return false;
            foreach (var translation in han)
            {
                if (row.Box.Width > translation.Box.Width * .72 ||
                    !Aligned(row, translation) && !(translation.Box.Left <= row.X && row.X <= translation.Box.Right &&
                        row.Box.IntersectsWith(translation.Box))) continue;
                foreach (var line in latin)
                {
                    if (line.Box.Width < row.Box.Width * 1.65 || !Aligned(line, translation) ||
                        line.Y <= row.Y || line.Text.Count(char.IsAsciiLetter) < 6) continue;
                    double scale = Math.Max(line.Box.Height, translation.Box.Height);
                    if (Math.Abs(line.Y - translation.Y) / scale is < .65 or > 2.1) continue;
                    var upper = line.Y < translation.Y ? line : translation;
                    if (row.Y < upper.Y && row.Box.Bottom >= upper.Box.Top - .1 * row.Box.Height &&
                        (upper == translation || row.Text.Count(char.IsUpper) >= 2))
                        return true;
                }
            }
            // Do not turn a lone, elevated name into history. Keep short utterances,
            // sentence case, punctuation and names accompanied by a translation.
            return latin.Length == 1 && (row.Y + bandTop) / frameHeight < .75 && row.Box.Height > frameHeight * .045 &&
                Regex.IsMatch(row.Text, @"^[A-Z][a-z]{2,}(?: [A-Z][a-z]{2,}){1,2}$") &&
                !han.Any(h => Aligned(row, h) && Math.Abs(h.Y - row.Y) < 2.5 * Math.Max(h.Box.Height, row.Box.Height));
        }
        var credits = latin.Where(IsCredit).ToArray();
        return credits.Length > 0 && rows.RemoveAll(credits.Contains) > 0;
    }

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
