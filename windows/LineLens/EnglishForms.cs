namespace LineLens;

internal static class EnglishForms
{
    public static string Verb(string word)
    {
        string lower = word.ToLowerInvariant();
        switch (lower)
        {
            case "went" or "gone": return "go";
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
            if (stem.EndsWith("at") || stem.EndsWith("iz") || stem.EndsWith("iv") ||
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
