using System.Text.RegularExpressions;

namespace LineLens;

internal static class CaptionStream
{
    internal readonly record struct Update(bool StartsAfterBoundary, bool Replace, List<string> Sentences);

    public static string Clean(string text) => string.Join(' ', Regex.Replace(text, ">>+|»", " >> ")
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(token => token is not ("*" or "•" or "·")));

    private static bool Speaker(string token) => token is ">>" or "-";

    private static bool Ends(string token)
    {
        var word = token.TrimEnd('"', '\'', '”', '’', ')', ']');
        if (word.EndsWith('!') || word.EndsWith('?')) return true;
        return word.EndsWith('.') && word.ToLowerInvariant() is not
            ("mr." or "mrs." or "ms." or "dr." or "prof." or "st." or "e.g." or "i.e.") &&
            !Regex.IsMatch(word, @"^(?:[A-Z]\.)+$");
    }

    private static bool Same(string left, string right) =>
        left.TrimEnd(',', '.', '!', '?').Equals(right.TrimEnd(',', '.', '!', '?'), StringComparison.OrdinalIgnoreCase);

    public static Update Assemble(string[] screen, string[] previous, string? last, TimeSpan gap, bool missedFrame)
    {
        // Match the tail of the previous screen, not the assembled sentence. Keep signs,
        // apostrophes and internal punctuation significant (e.g. -15, can't and 3.50).
        int overlap = last == null ? 0 : Math.Min(previous.Length, screen.Length);
        while (overlap > 0)
        {
            int i = 0;
            while (i < overlap && Same(previous[previous.Length - overlap + i], screen[i])) i++;
            if (i == overlap) break;
            overlap--;
        }
        string tail = last?[(last.LastIndexOf(' ') + 1)..] ?? "";
        bool speaker = screen.Any(Speaker);
        bool complete = Ends(tail);
        bool multiple = screen.SkipLast(1).Any(Ends);
        bool fullPrefix = overlap == previous.Length && overlap > 0;
        string observed = string.Join(' ', screen);
        // Leave ordinary A/B captions and whole-line OCR revisions to the conservative comparator.
        if (!speaker && last != null && Same(last, string.Join(' ', previous)) && (fullPrefix || overlap == screen.Length) &&
            (!multiple || complete && Ends(screen[^1]))) return new(false, false, [observed]);
        if (overlap == 1 && (!speaker || Speaker(screen[0])) ||
            overlap > 0 && !Same(tail, screen[overlap - 1])) overlap = 0;
        if (overlap == 0 && last != null && last.StartsWith(observed + " ", StringComparison.OrdinalIgnoreCase))
            return new(false, false, [observed]);

        var sentences = new List<string>();
        string sentence = "";
        bool replace = false;
        if (last != null && !complete && previous.Length != 0)
        {
            if (overlap > 0 && Ends(screen[overlap - 1]) && ".!?".Contains(screen[overlap - 1][^1]))
            {
                sentences.Add(last + screen[overlap - 1][^1]);
                replace = true;
            }
            else if (overlap < screen.Length && !Speaker(screen[overlap]) && last.Length < 350)
            {
                // Aligned revisions can differ only by a number or negation, even after a missed frame.
                bool aligned = Same(previous[0], screen[0]) ||
                    previous.Length >= 2 && screen.Length >= 2 && Same(previous[^2], screen[^2]) && Same(previous[^1], screen[^1]);
                bool continuation = !aligned && gap < TimeSpan.FromSeconds(1.8) &&
                    (tail.EndsWith('.') || tail.EndsWith(',') || tail.EndsWith('-') ||
                     missedFrame && char.IsLower(screen[0][0]));
                if (overlap > 0 || continuation)
                {
                    sentence = last;
                    replace = true;
                }
            }
        }
        foreach (string token in screen.Skip(overlap))
        {
            if (!Speaker(token))
            {
                if (sentence.Length > 0 && !sentence.EndsWith('-')) sentence += " ";
                sentence += token;
                if (!Ends(token)) continue;
            }
            if (sentence.Length != 0) sentences.Add(sentence);
            sentence = "";
        }
        if (sentence.Length > 0) sentences.Add(sentence);
        return new(Speaker(screen[0]) || overlap > 0, replace, sentences);
    }
}
