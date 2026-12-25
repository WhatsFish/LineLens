using System.Text.RegularExpressions;

namespace LineLens;

internal sealed record StudySection(string Title, List<string> Rows)
{
    public string Page => Title switch
    {
        "词形变化" or "派生词" or "词源" => "词形与词源",
        "近义词辨析" or "例句" or "搭配与例句" => "辨析与例句",
        _ => "释义与用法"
    };
}

internal sealed record StudyCard(string Translation, IReadOnlyList<StudyTopic> Topics, StudyTopic? Selected,
    IReadOnlyList<StudySection> Sections, string Plain = "")
{
    private const string Titles = "音标与词性|核心含义|本句用法|常见搭配|例句|词形变化|派生词|词源|近义词辨析|一句话记住|常见变体|相似表达|关键结构|搭配与例句";
    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["词形"] = "词形变化", ["分词"] = "词形变化", ["同根词"] = "派生词", ["构词与词源"] = "词源",
        ["近义与反义"] = "近义词辨析", ["近反义辨析"] = "近义词辨析", ["记忆提示"] = "一句话记住",
        ["一句话"] = "一句话记住", ["核心感觉"] = "核心含义", ["例如"] = "例句",
        ["本句常用结构"] = "关键结构", ["常见口语变体"] = "常见变体"
    };
    private static readonly Regex Heading = new(
        $@"({string.Join('|', Aliases.Keys)}|{Titles})\s*(?:[：:｜|]|为|有|$)");
    private static readonly Regex TopicLine = new(
        @"^(词汇|短语|搭配|句式|语境)(?:\s*[｜|]\s*([^｜|]*)[｜|]|\s+(.+?)\s{2,})(.*)$");

    public static bool HasTopicLine(string answer) =>
        answer.Split('\n').Any(line => TopicLine.IsMatch(line.Trim(' ', '*', '#', '\t', '\r')));

    public string Notes(string source)
    {
        if (Selected == null) return source + "\n\n" + Plain;
        var lines = new List<string> { Selected.Expression, Selected.Meaning };
        if (Translation.Length > 0) lines.Insert(0, Translation);
        foreach (var section in Sections)
        {
            lines.Add(section.Title);
            lines.AddRange(section.Rows);
        }
        return source + "\n\n" + string.Join('\n', lines);
    }

    // WordLookup already emits only complete JSON string values. Sentence and
    // detail streams, in contrast, must not publish a partial line.
    public static StudyCard? Parse(string answer, string source, bool streaming = false,
        string word = "", StudyTopic? target = null)
    {
        if (streaming && word.Length == 0) answer = answer[..(answer.LastIndexOf('\n') + 1)];
        var lines = answer.Split('\n').Select(s => s.Trim(' ', '*', '#', '\t', '\r')).Where(s => s.Length > 0).ToArray();
        if (lines.Length == 0) return null;
        var topics = new List<StudyTopic>();
        var sections = new List<StudySection>();
        int start = 0;
        string translation = "";
        if (target != null) topics.Add(target);
        else if (word.Length != 0)
        {
            if (lines.Length < 2 || lines[0] != word || !StudyPoint.Match(source, word).Success) return null;
            topics.Add(new("词汇", word, lines[1]));
            start = 2;
        }
        else translation = lines[start++];

        string? title = word.Length == 0 ? null : "音标与词性";
        void Append(string value)
        {
            value = value.Trim();
            if (value.Length == 0 || title == null) return;
            var section = sections.FirstOrDefault(s => s.Title == title);
            if (section == null) sections.Add(new(title, [value]));
            else if (!section.Rows.Contains(value)) section.Rows.Add(value);
        }

        foreach (string line in lines.Skip(start))
        {
            string text = line;
            var row = TopicLine.Match(text);
            if (row.Success)
            {
                if (sections.Count > 0) break;
                var expression = (row.Groups[2].Value + row.Groups[3].Value).Trim();
                string meaning = row.Groups[4].Value.Trim();
                var topic = StudyTopic.Ground(source, row.Groups[1].Value, expression, meaning);
                if (topic == null || meaning.Length == 0)
                {
                    if (topics.Count == 0 || target != null) return null;
                    continue;
                }
                if (target != null && target.Expression != topic.Expression) return null;
                int repeated = topics.FindIndex(t => t.Expression == topic.Expression);
                if (repeated < 0)
                {
                    if (topics.Count < 12) topics.Add(topic);
                    continue;
                }
                if (meaning == topics[repeated].Meaning || meaning.Length <= 20 && !Heading.IsMatch(meaning)) continue;
                if (repeated != 0) (topics[0], topics[repeated]) = (topics[repeated], topics[0]);
                text = meaning;
                title = "本句用法";
            }
            if (topics.Count == 0 || text.StartsWith("以下是")) continue;
            if (text.StartsWith("详解对象"))
            {
                var owner = text[4..].Trim(' ', '：', ':', '｜', '|');
                if (owner != topics[0].Expression && owner != topics[0].Label) return null;
                continue;
            }
            var markers = Heading.Matches(text);
            if (markers.Count == 0 && text.IndexOfAny(['｜', '|']) >= 0) continue;
            if (title == null && target == null) title = "本句用法";
            int offset = 0;
            foreach (Match marker in markers)
            {
                Append(text[offset..marker.Index]);
                var key = marker.Groups[1].Value;
                title = Aliases.GetValueOrDefault(key, key);
                offset = marker.Index + marker.Length;
                if (title == "本句用法" && text[offset..].IndexOfAny(['｜', '|']) is int separator && separator > 0)
                {
                    var owner = text.Substring(offset, separator).Trim();
                    int index = topics.FindIndex(t => t.Expression.Equals(owner, StringComparison.OrdinalIgnoreCase) || t.Label == owner);
                    if (index > 0 && sections.Count > 0 || index < 0 && StudyPoint.Match(source, owner).Success) return null;
                    if (index >= 0)
                    {
                        (topics[0], topics[index]) = (topics[index], topics[0]);
                        offset += separator + 1;
                    }
                }
            }
            Append(text[offset..]);
        }
        var form = sections.FirstOrDefault(s => s.Title == "音标与词性");
        if (form != null && form.Rows.Any(s => s.Contains("形容词") || s.Contains("adj.")) &&
            !form.Rows.Any(s => s.Contains("名词") || s.Contains(" n.")))
            sections.RemoveAll(s => s.Title == "词形变化" && s.Rows.Any(r => r.Contains("可数") || r.Contains("复数")));
        if (!streaming && (topics.Count == 0 || sections.Count == 0)) return null;
        var choices = word.Length == 0 && target == null ? StudyTopic.Select(source, topics) : topics;
        return new(translation, choices, choices.FirstOrDefault(), sections);
    }
}
