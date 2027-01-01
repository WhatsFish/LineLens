using System.IO;

namespace LineLens;

internal sealed class OfflineDictionary() : SqliteDatabase(
    Path.Combine(AppContext.BaseDirectory, "ECDICT.sqlite"), "词典", readOnly: true)
{
    private string[]? Find(string term) =>
        Execute("SELECT phonetic || char(10) || meaning FROM entries WHERE term = ?",
            term.ToLowerInvariant().Replace('’', '\'')).SingleOrDefault()?.Split('\n');

    internal StudyCard? Lookup(string line, WordLookup.Target target, string translation)
    {
        var topic = new StudyTopic("词汇", target.Word, "");
        var entry = Find(target.Word);
        var prefix = "";
        if (entry == null)
        {
            var lemma = EnglishForms.Bookmark(topic, line, wordIndex: target.Index);
            if (lemma.Equals(target.Word, StringComparison.OrdinalIgnoreCase) || Find(lemma) is not { } fallback)
                return null;
            entry = fallback;
            prefix = lemma + "  ";
        }
        topic = topic with { Meaning = entry[1] };
        List<StudySection> sections = [];
        if (entry[0].Length > 0) sections.Add(new("音标与词性", [$"{prefix}/{entry[0]}/"]));
        if (entry.Length > 2) sections.Add(new("其他释义", [.. entry.Skip(2)]));
        return new(translation, [topic], topic, sections);
    }

    internal StudyCard? Phrase(string line, WordLookup.Target target, string translation)
    {
        var tokens = WordLookup.Tokens(line).ToArray();
        int index = Array.IndexOf(tokens, target);
        for (int length = Math.Min(6, tokens.Length); length >= 2; length--)
        for (int start = Math.Max(0, index - length + 1); start <= Math.Min(index, tokens.Length - length); start++)
        {
            var last = tokens[start + length - 1];
            var phrase = line[tokens[start].Index..(last.Index + last.Word.Length)].ToLowerInvariant();
            if (Find(phrase) is not { } entry) continue;
            var topic = new StudyTopic("短语", phrase, entry[1]);
            return new(translation, [topic], topic, []);
        }
        return null;
    }
}
