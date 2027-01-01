using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Text.RegularExpressions;

namespace LineLens;

internal sealed record CaptionDisplay(string Text, string? Hint, IReadOnlyList<StudyPoint> Points);

internal sealed class Caption(string text, DateTimeOffset time) : INotifyPropertyChanged
{
    public string Text { get; private set; } = text;
    internal CaptionStill? Still { get; set; }
    public CaptionDisplay Display { get; private set; } = new(text, null, []);
    public DateTimeOffset Time { get; } = time;
    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Improve(string observed)
    {
        Text = observed;
        Highlight(null);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
    }

    internal void Highlight(string? hint, IReadOnlyList<StudyPoint>? points = null)
    {
        Display = new(Text, hint, points ?? []);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Display)));
    }
}

internal sealed class CaptionHistory
{
    private DateTimeOffset lastSeen;
    private int blanks;
    private string[] previousScreen = [];
    public ObservableCollection<Caption> Lines { get; } = [];
    public Caption? Current { get; private set; }

    public void Clear()
    {
        ClearStills();
        Current = null;
        blanks = 0;
        previousScreen = [];
        Lines.Clear();
    }

    public void BreakStream() => previousScreen = [];

    public void ClearStills()
    {
        foreach (var caption in Lines.TakeLast(120)) caption.Still = null;
    }

    public void Record(string text, DateTimeOffset now, Action<Caption>? reviseEarlier = null, CaptionStill? still = null)
    {
        int count = Lines.Count;
        var tail = Lines.LastOrDefault();
        var prior = tail?.Text;
        if (still?.Disabled.IsCancellationRequested == true) still = null;
        Assemble(text, now, caption =>
        {
            caption.Still = still;
            reviseEarlier?.Invoke(caption);
        });
        if (tail != null && tail.Text != prior) tail.Still = still;
        for (int i = count; i < Lines.Count; i++)
        {
            Lines[i].Still = still;
            if (i >= 120) Lines[i - 120].Still = null;
        }
    }

    private void Assemble(string text, DateTimeOffset now, Action<Caption>? reviseEarlier)
    {
        text = CaptionStream.Clean(text);
        if (!text.Any(char.IsLetterOrDigit))
        {
            Current = null;
            blanks++;
            return;
        }

        // At the normal poll rate this bridges one missed frame, not a later repetition.
        bool adjacent = blanks <= 1 && now >= lastSeen && now - lastSeen <= TimeSpan.FromSeconds(2);
        var gap = now - lastSeen;
        bool missedFrame = blanks == 1;
        blanks = 0;
        lastSeen = now;
        var last = adjacent ? Lines.LastOrDefault() : null;
        var screen = text.Split(' ');
        if (last != null && previousScreen.SequenceEqual(screen))
        {
            Current = last;
            return;
        }
        if (last != null && previousScreen.Length > 0 && ReconcileScreen(screen, now, reviseEarlier))
        {
            Current = Lines[^1];
            return;
        }
        var update = CaptionStream.Assemble(screen, previousScreen, last?.Text, gap, missedFrame);
        previousScreen = screen;
        int start = 0;
        if (last != null && !update.Replace && !update.StartsAfterBoundary && update.Sentences.Count > 0)
        {
            var sentence = update.Sentences[0];
            // A clipped or corrected screen can defeat token overlap. Only reuse its
            // leading sentence, never a repeat after a speaker or a consumed prefix.
            bool single = update.Sentences.Count == 1 && screen[^1] is not (">>" or "-");
            var decision = single || SameWords(last.Text, sentence) ? Compare(last.Text, sentence) : Decision.Append;
            if (decision != Decision.Append)
            {
                Current = last;
                if (decision == Decision.Improve) last.Improve(sentence);
                start = 1;
            }
        }
        for (int i = start; i < update.Sentences.Count; i++)
        {
            var sentence = update.Sentences[i];
            if (i == 0 && update.Replace && last != null)
            {
                Current = last;
                if (last.Text != sentence) last.Improve(sentence);
            }
            else
            {
                Current = new Caption(sentence, now);
                Lines.Add(Current);
            }
        }
        if (update.Sentences.Count == 0) Current = last;
    }

    // A screen can hold more than one sentence. Compare it as a unit before treating
    // its first sentence as a continuation of the last row in history.
    private bool ReconcileScreen(string[] screen, DateTimeOffset now, Action<Caption>? reviseEarlier)
    {
        static IEnumerable<int> Speakers(string[] words) => words.Index().Where(p => p.Item is ">>" or "-").Select(p => p.Index);
        if (!Speakers(screen).SequenceEqual(Speakers(previousScreen))) return false;
        var previous = CaptionStream.Assemble(previousScreen, [], null, default, false).Sentences;
        if (previous.Count < 2 || previous.Count > Lines.Count) return false;
        int start = Lines.Count - previous.Count;
        // A sliding window may contain only the tail of an assembled row.
        for (int i = 0; i < previous.Count; i++)
            if (previous[i] != Lines[start + i].Text) return false;
        var incoming = CaptionStream.Assemble(screen, [], null, default, false).Sentences;
        if (incoming.Count < previous.Count)
        {
            string text = string.Join(' ', incoming);
            string prior = string.Join(' ', previous);
            return text.Length >= 10 && (prior.StartsWith(text + " ", StringComparison.OrdinalIgnoreCase) ||
                prior.EndsWith(" " + text, StringComparison.OrdinalIgnoreCase) || SameWords(prior, text));
        }
        // An unchanged first sentence is still on screen when the second turn changes.
        if (incoming.Count >= previous.Count && incoming[0] == previous[0] && !Speakers(screen).Any())
        {
            int prefix = incoming.Zip(previous).TakeWhile(p => p.First == p.Second).Count();
            if (prefix == previous.Count || prefix == previous.Count - 1 &&
                Compare(previous[^1], incoming[prefix], paired: true) == Decision.Append)
            {
                foreach (var sentence in incoming.Skip(prefix)) Lines.Add(new Caption(sentence, now));
                previousScreen = screen;
                return true;
            }
        }
        if (incoming.Count != previous.Count) return false;
        var revisions = new List<int>();
        for (int i = 0; i < incoming.Count; i++)
        {
            var decision = Compare(previous[i], incoming[i], paired: true);
            if (decision == Decision.Append) return false;
            if (decision == Decision.Improve) revisions.Add(i);
        }
        foreach (int i in revisions)
        {
            var line = Lines[start + i];
            line.Improve(incoming[i]);
            if (line != Lines[^1]) reviseEarlier?.Invoke(line);
        }
        if (revisions.Count > 0)
        {
            if (incoming.SequenceEqual(Lines.Skip(start).Select(c => c.Text))) previousScreen = screen;
            else if (!Speakers(screen).Any())
                previousScreen = Lines.Skip(start).SelectMany(c => c.Text.Split(' ')).ToArray();
        }
        return true;
    }

    public IReadOnlyList<Caption> Preceding(Caption selected)
    {
        int index = Lines.IndexOf(selected);
        if (index < 0) throw new InvalidOperationException("这条字幕已更新，请重新选择。");
        int start = Math.Max(0, index - 8);
        return Lines.Skip(start).Take(index - start).ToArray();
    }

    public string Context(Caption selected) => string.Join("\n", Preceding(selected).Select(line => line.Text));

    private enum Decision { Append, Keep, Improve }

    private static MatchCollection Words(string line) => Regex.Matches(line.Replace('’', '\''), @"\p{L}+(?:'\p{L}+)*|\d+");
    private static IEnumerable<string> Numbers(string line) =>
        Regex.Matches(line, @"[+-]?\d+(?:[.:,]\d+)*").Select(m => m.Value);

    internal static bool SameWords(string old, string next) => Numbers(old).SequenceEqual(Numbers(next)) &&
        (Words(old).Select(w => w.Value).SequenceEqual(Words(next).Select(w => w.Value), StringComparer.OrdinalIgnoreCase)
            || ContractionRevision(old, next) != null);

    // A single apostrophe can become a space or vertical stroke. Require the
    // rest of a substantial line to match; never invent a corrected spelling.
    private static Decision? ContractionRevision(string old, string next)
    {
        var a = old.TrimEnd('.', '!', '?');
        var b = next.TrimEnd('.', '!', '?');
        if (a.Length != b.Length || a.Length < 16) return null;
        int index = a.AsSpan().CommonPrefixLength(b);
        if (index == a.Length || !a.AsSpan(index + 1).SequenceEqual(b.AsSpan(index + 1)) ||
            !"'’ ilIL|".Contains(b[index])) return null;
        foreach (Match match in Regex.Matches(a, @"\b(?:you|we|they)(['’ il|])(?:re|ve|ll)\b",
                     RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            if (match.Groups[1].Index != index) continue;
            var context = Words(a.Remove(match.Index, match.Length));
            if (context.Count < 3 || context.Sum(word => word.Length) < 10) return null;
            bool before = a[index] is '\'' or '’', after = b[index] is '\'' or '’';
            if (before != after) return after ? Decision.Improve : Decision.Keep;
            return old == a && next != b ? Decision.Improve : Decision.Keep;
        }
        return null;
    }

    private static Decision Compare(string old, string next, bool paired = false)
    {
        if (old == next) return Decision.Keep;
        if (!Numbers(old).SequenceEqual(Numbers(next))) return Decision.Append;
        if (ContractionRevision(old, next) is { } revision) return revision;

        var a = Words(old);
        var b = Words(next);
        var comparer = StringComparer.OrdinalIgnoreCase;
        int common = Math.Min(a.Count, b.Count), head = 0, tail = 0;
        while (head < common && comparer.Equals(a[head].Value, b[head].Value)) head++;
        while (tail < common - head && comparer.Equals(a[^(tail + 1)].Value, b[^(tail + 1)].Value)) tail++;

        if (head == a.Count && head == b.Count)
        {
            int before = Noise(old), after = Noise(next);
            before += Regex.Count(old, @"(?<=[a-z])-(?=[a-z])");
            after += Regex.Count(next, @"(?<=[a-z])-(?=[a-z])");
            return after < before || after == before && !".?!".Contains(old[^1]) && ".?!".Contains(next[^1])
                ? Decision.Improve : Decision.Keep;
        }

        string[] Changes(MatchCollection words) =>
            words.Skip(head).Take(words.Count - head - tail).Select(m => m.Value).ToArray();
        var left = Changes(a);
        var right = Changes(b);
        bool negation = left.Concat(right).Any(IsNegation);
        if (!negation && head == 0 && tail >= 3 && left.Length == 1 && right.Length == 1 &&
            a.Skip(1).Sum(word => word.Length) >= 10)
        {
            if (DamagedLead(old, left[0], right[0])) return Decision.Keep;
            if (DamagedLead(next, right[0], left[0])) return Decision.Improve;
        }
        if (paired && !negation && left.Length == 1 && right.Length == 1 && head + tail >= 2)
        {
            if (BrokenAccent(left[0], right[0])) return Decision.Improve;
            if (BrokenAccent(right[0], left[0])) return Decision.Keep;
        }
        if (!negation && common >= 3)
        {
            if (IsFragment(a, b, old, next, head, tail)) return Decision.Improve;
            if (IsFragment(b, a, next, old, head, tail)) return Decision.Keep;
        }
        if (left.Length == 0 || right.Length == 0) return Decision.Append;

        // A common ending is not enough. Require a substantial unchanged anchor
        // and evidence of damaged lettering in the differing span itself.
        if (head + tail < 2 || Math.Max(left.Length, right.Length) > 3) return Decision.Append;
        int anchor = a.Take(head).Concat(a.TakeLast(tail)).Sum(w => w.Length);
        if (anchor < 7) return Decision.Append;

        int Damage(string line, MatchCollection words)
        {
            int start = head == 0 ? 0 : words[head - 1].Index + words[head - 1].Length;
            int end = tail == 0 ? line.Length : words[^tail].Index;
            return Noise(line[start..end]);
        }
        int oldDamage = Damage(old, a), newDamage = Damage(next, b);
        int damage = Math.Max(oldDamage, newDamage);
        var preferred = newDamage < oldDamage ? Decision.Improve : Decision.Keep;
        if (!negation && left.Length != right.Length && SameSpelling(left, right))
        {
            if (oldDamage != newDamage) return preferred;
            return right.Length > left.Length ? Decision.Improve : Decision.Keep;
        }
        if (paired && !negation && left.Length == 1 && right.Length == 1 &&
            !IsName(left[0]) && !IsName(right[0]) && Math.Min(left[0].Length, right[0].Length) >= 5 &&
            MissingInternalGlyph(left[0], right[0]))
            return right[0].Length > left[0].Length ? Decision.Improve : Decision.Keep;
        if ((head + tail < 3 || anchor < 10) && damage < 3) return Decision.Append;
        if (negation && (damage < 2 || left.Concat(right).Any(IsAffirmative))) return Decision.Append;
        if (left.Any(IsName) && right.Any(IsName) && !left.Concat(right).Any(IsStrayLetter))
            return Decision.Append;
        if (left.Length == 1 && right.Length == 1)
        {
            var x = left[0];
            var y = right[0];
            if (IsName(x) || IsName(y)) return Decision.Append;
            if (Math.Min(x.Length, y.Length) >= 5 && MissingInternalGlyph(x, y))
                return y.Length > x.Length ? Decision.Improve : Decision.Keep;
            if (head > 0 && tail >= 3 && (IsTruncated(x, y) || IsTruncated(y, x)))
                return y.Length > x.Length ? Decision.Improve : Decision.Keep;
        }
        int threshold = head == 0 && left.Length != right.Length && tail >= 4 ? 1 : 2;
        return damage < threshold ? Decision.Append : preferred;
    }

    private static bool DamagedLead(string source, string clean, string damaged)
    {
        // A lost apostrophe and a misread vertical stroke can turn a pronoun into
        // a consonant cluster. Do not equate arbitrary short words or names.
        if (clean is "I'm" or "I'd" && damaged.Length == 2 && damaged[^1] == clean[^1])
            return damaged[0] == 'I' || Regex.IsMatch(damaged, @"^[B-DF-HJ-NP-TV-Z][md]$");
        return clean.Length == 2 && clean[1] == 'h' && "AEOU".Contains(clean[0]) &&
            source.StartsWith(clean + ",", StringComparison.Ordinal) &&
            damaged.Length == 3 && damaged[0] == clean[0] && Regex.IsMatch(damaged[1..], "^[hn][rl]$");
    }

    private static bool BrokenAccent(string damaged, string clean)
    {
        if (damaged.Length < 6 || damaged.Length != clean.Length || !clean.All(char.IsAsciiLetter) ||
            damaged[0] == clean[0] || char.IsAscii(damaged[1]) || damaged[2..] != clean[2..]) return false;
        return damaged[1].ToString().Normalize(NormalizationForm.FormD)[0] == clean[1];
    }

    // OCR can punctuate a cut line. Compare aligned words before counting the
    // unmatched span, which can include both a clipped glyph and a missing edge.
    private static bool IsFragment(MatchCollection part, MatchCollection whole, string text, string full,
        int head, int tail)
    {
        if (part.Count > whole.Count) return false;
        bool punctuated = ".?!".Contains(text[^1]);
        if (tail == part.Count)
        {
            var lead = full[..whole[^tail].Index].TrimEnd();
            return lead.Length > 0 && !".?!".Contains(lead[^1]) &&
                !(lead.EndsWith(',') && whole.Count == tail + 1 && IsName(whole[0].Value));
        }
        if (tail >= 3 && tail == part.Count - 1 && part[0].Length >= 2 && !IsName(part[0].Value) &&
            whole[^(tail + 1)].Value.EndsWith(part[0].Value, StringComparison.OrdinalIgnoreCase)) return true;

        if (head == part.Count)
        {
            var extra = whole[head];
            var boundary = full[(whole[head - 1].Index + whole[head - 1].Length)..extra.Index];
            if (IsName(extra.Value) || boundary.IndexOfAny(['.', '?', '!']) >= 0) return false;
            // Two complete sentences differing by a final word can be a real edit.
            return !punctuated || !".?!".Contains(full[^1]) || whole.Count > head + 1;
        }
        if (head < 3) return false;
        var cut = part[head].Value;
        var intact = whole[head].Value;
        if (head == part.Count - 1 && cut.Length >= 2 && !IsName(cut) && !punctuated)
            return intact.StartsWith(cut, StringComparison.OrdinalIgnoreCase);

        // A one-letter remnant is not a second name. Demand an otherwise exact
        // alignment on both sides, including at least two words after the cut.
        if (part.Count - head < 3 || !IsStrayLetter(cut) || !char.IsLower(cut[0]) || intact.Length != 2 ||
            !intact.EndsWith(cut, StringComparison.OrdinalIgnoreCase)) return false;
        for (int i = head + 1; i < part.Count; i++)
            if (!part[i].Value.Equals(whole[i].Value, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static bool SameSpelling(string[] left, string[] right)
    {
        var a = string.Concat(left).ToLowerInvariant();
        var b = string.Concat(right).ToLowerInvariant();
        if (a == b) return true;
        if (Math.Min(a.Length, b.Length) < 5) return false;
        if (left.Any(IsName) && right.Any(IsName)) return false;
        return MissingInternalGlyph(a, b) || a.Length == b.Length && a.Zip(b).Count(pair => pair.First != pair.Second) == 1;
    }

    private static bool IsName(string word) => word.Length > 1 && char.IsUpper(word[0]) &&
        (word.Skip(1).All(char.IsLower) || word.Length > 2 && word[1] == '\'' && char.IsUpper(word[2]));

    private static bool IsStrayLetter(string word) => word.Length == 1 && !"aAiI".Contains(word[0]);

    private static bool IsTruncated(string shortWord, string fullWord) =>
        shortWord.Length == 2 && fullWord.Length >= 4 && fullWord.StartsWith(shortWord, StringComparison.Ordinal) &&
        !Regex.IsMatch(shortWord, "^(am|an|as|at|be|by|do|go|he|if|in|is|it|me|my|of|on|or|so|to|up|us|we)$");

    private static bool IsNegation(string word) =>
        word.ToLowerInvariant() is "no" or "not" or "never" or "neither" or "nor" or "nothing" or "without" or "cannot"
        || word.EndsWith("n't", StringComparison.OrdinalIgnoreCase);

    private static bool IsAffirmative(string word) =>
        word.ToLowerInvariant() is "can" or "could" or "would" or "will" or "do" or "does" or "did" or "should";

    private static int Noise(string text)
    {
        var value = text.Replace('’', '\'');
        // Broken contractions, mixed case and isolated strokes are stronger evidence
        // than a single accent or stray punctuation mark.
        int broken = Regex.Count(value, @"[a-z][A-Z]|([a-z])\1\1|[a-z][""•#@&$\[\]]|(?<!')\b[b-hj-zB-HJ-Z]\b(?!')")
            + Regex.Count(value, @"[a-z]'(?!s\b|t\b|m\b|d\b|ll\b|ve\b|re\b)[a-z]|'\w+'[A-Z]")
            + Regex.Count(value, @"[bcdfghjklmnpqrstvwxz]x[bcdfghjklmnpqrstvwxz]");
        return 2 * broken + Regex.Count(value, @"[^\x00-\x7f]|[a-z][,.][a-z]|[a-z]\d|\d'\p{L}");
    }

    private static bool MissingInternalGlyph(string a, string b)
    {
        if (a.Length > b.Length) (a, b) = (b, a);
        if (b.Length - a.Length != 1 || a[0] != b[0] || a[^1] != b[^1]) return false;
        int i = 0;
        while (i < a.Length && a[i] == b[i]) i++;
        return i >= 2 && i <= a.Length - 2 && a.AsSpan(i).SequenceEqual(b.AsSpan(i + 1));
    }
}
