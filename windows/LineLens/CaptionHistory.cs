using System.Collections.ObjectModel;
using System.Text.RegularExpressions;

namespace LineLens;

internal sealed class Caption(string text, DateTimeOffset time)
{
    public string Text { get; } = text;
    public DateTimeOffset Time { get; } = time;
    internal string Key { get; } = new string(text.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    internal string Numbers { get; } = string.Join(" ", Regex.Matches(text, @"\d+(?:[.:,]\d+)*").Select(m => m.Value));
}

internal sealed class CaptionHistory
{
    public ObservableCollection<Caption> Lines { get; } = [];
    public Caption? Current { get; private set; }

    public void Clear()
    {
        Current = null;
        Lines.Clear();
    }

    public void Record(string text, DateTimeOffset now)
    {
        var next = new Caption(text.Trim(), now);
        if (next.Key.Length == 0)
        {
            Current = null;
            return;
        }

        if (Lines.Count > 0)
        {
            var last = Lines[^1];
            var old = last.Key;
            var key = next.Key;
            bool recent = last == Current || now - last.Time < TimeSpan.FromSeconds(6);
            bool sameNumbers = next.Numbers == last.Numbers;
            if (sameNumbers && key == old)
            {
                Current = last;
                return;
            }

            // Don't collapse a changed count (including 12 -> 120) into a partial line.
            if (recent && (sameNumbers || next.Numbers.Length == 0 || last.Numbers.Length == 0))
            {
                if (key.Length >= 10 && IsFragment(key, old))
                {
                    Current = last;
                    return;
                }
                if (old.Length >= 6 && IsFragment(old, key))
                {
                    Current = new Caption(next.Text, last.Time);
                    Lines[^1] = Current;
                    return;
                }
                if (sameNumbers && IsSingleGlyphChange(old, key))
                {
                    Current = last;
                    return;
                }
            }
        }
        Current = next;
        Lines.Add(next);
    }

    public string Context(Caption selected)
    {
        int index = Lines.IndexOf(selected);
        if (index < 0) throw new InvalidOperationException("这条字幕已更新，请重新选择。");
        int start = Math.Max(0, index - 8);
        return string.Join("\n", Lines.Skip(start).Take(index - start).Select(line => line.Text));
    }

    private static bool IsFragment(string part, string whole) =>
        whole.StartsWith(part, StringComparison.Ordinal) || whole.EndsWith(part, StringComparison.Ordinal);

    private static bool IsSingleGlyphChange(string a, string b)
    {
        if (a.Length > b.Length) (a, b) = (b, a);
        if (a.Length < 20 || b.Length - a.Length > 1) return false;
        int i = 0;
        while (i < a.Length && a[i] == b[i]) i++;
        return i == a.Length || a.AsSpan(i + (a.Length == b.Length ? 1 : 0)).SequenceEqual(b.AsSpan(i + 1));
    }
}
