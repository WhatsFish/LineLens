using System.Text.RegularExpressions;

namespace LineLens;

internal static class EnglishForms
{
    private static readonly HashSet<string> Fixed = new(
        "news logistics physics politics economics series species goods clothes scissors trousers analysis business status means headquarters mathematics this his its was has yes gas morning evening ceiling during spring thing something everything nothing building wedding clothing bedding".Split(' '));

    public static string Bookmark(StudyTopic topic, string sentence, string form = "", int? wordIndex = null)
    {
        var label = topic.Label;
        var words = label.ToLowerInvariant().Split(' ');
        string first = words[0];
        if (!first.All(char.IsAsciiLetter) || Fixed.Contains(first)) return label;
        if (topic.Kind is "短语" or "搭配" && words.Length >= 2)
        {
            if (first is "used" or "interested" or "fed" or "based" or "supposed" or "related" or "known" or "born" or "tired" or "according") return label;
            if (Regex.IsMatch(words[1], "^(up|down|in|out|on|off|over|through|into|to|at|with|for|away|back|after|around|across|along|from|about|of)$")
                || words.Length >= 3 && words[1] is "a" or "an" or "the" || words[^1] == "of")
            {
                var stem = Verb(first);
                if (stem != first) return stem + label[first.Length..];
            }
            return label;
        }
        if (topic.Kind != "词汇" || words.Length != 1 || label.All(char.IsUpper)) return label;
        var match = StudyPoint.Match(sentence, label);
        int position = wordIndex ?? match.Index;
        if (!match.Success || position > 0 && char.IsUpper(sentence[position])) return label;
        var before = sentence[..position].TrimEnd().ToLowerInvariant();
        bool adjective = Regex.IsMatch(form, @"形容词|\badj\.");
        bool noun = Regex.IsMatch(form, @"名词|\bn\.");
        bool verb = Regex.IsMatch(form, @"(?<!助)动词|\bv[ti]?\.");
        if (adjective && !verb && !noun) return label;
        if (first.EndsWith("ing") && (noun && !verb || !verb &&
            !Regex.IsMatch(before, @"\b(?:am|are|is|was|were|be|been|being|started|kept|enjoy|enjoyed|finished|still|and)$"))) return label;
        if (first.EndsWith("ed") && (first.EndsWith("eed") || !verb && (noun ||
            Regex.IsMatch(before, @"\b(?:the|a|an|this|that|very|quite|so|too)$")))) return label;
        if (first.EndsWith("ous") || first.EndsWith("us") || first.EndsWith("is") || first.EndsWith("ness")) return label;
        if (first == "lives")
            return Regex.IsMatch(before, @"\b(many|several|both|our|their|more|human|saved|lost|\d+)$") ? "life" : "live";
        return first switch
        {
            "children" => "child", "women" => "woman", "men" => "man", "feet" => "foot", "teeth" => "tooth",
            "mice" => "mouse", "people" => "person", "knives" => "knife", "wives" => "wife",
            "interested" or "tired" or "excited" or "bored" or "worried" or "used" or "based" => label,
            _ => Verb(first)
        };
    }

    public static string Verb(string word)
    {
        string lower = word.ToLowerInvariant();
        switch (lower)
        {
            case "went" or "gone": return "go";
            case "won": return "win";
            case "took" or "taken": return "take";
            case "made": return "make";
            case "threw" or "thrown": return "throw";
            case "dug": return "dig";
            case "got" or "gotten": return "get";
            case "had" or "has": return "have";
            case "gave" or "given": return "give";
            case "brought": return "bring";
            case "ran": return "run";
            case "spoke" or "spoken": return "speak";
            case "broke" or "broken": return "break";
            case "led": return "lead";
            case "saw" or "seen": return "see";
            case "left": return "leave";
            case "felt": return "feel";
            case "paid": return "pay";
            case "said": return "say";
            case "kept": return "keep";
            case "came": return "come";
        }
        if (lower.Length > 4 && (lower.EndsWith("ied") || lower.EndsWith("ies"))) return lower[..^3] + "y";
        if (lower.Length > 4 && (lower.EndsWith("ed") || lower.EndsWith("ing")))
        {
            var stem = lower.EndsWith("ed") ? lower[..^2] : lower[..^3];
            if (stem.Length > 2 && stem[^1] == stem[^2] && "bdgmnprt".Contains(stem[^1])) return stem[..^1];
            if (stem.Length > 4 && stem.EndsWith("at") || stem.EndsWith("iz") || stem.EndsWith("iv") ||
                stem.EndsWith("ur") || stem.EndsWith("lv") || stem is "mak" or "tak" or "mov" or "us" or "sav" or "lik")
                return stem + "e";
            return stem;
        }
        if (lower.Length > 4 && (lower.EndsWith("ches") || lower.EndsWith("shes") ||
            lower.EndsWith("sses") || lower.EndsWith("xes") || lower.EndsWith("oes"))) return lower[..^2];
        if (lower.Length > 3 && lower.EndsWith('s') && !lower.EndsWith("ss")) return lower[..^1];
        return lower;
    }
}
