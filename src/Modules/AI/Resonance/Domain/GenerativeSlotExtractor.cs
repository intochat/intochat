using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static class GenerativeSlotExtractor
{
    public static bool TryExtractSlotValue(
        string utterance,
        IReadOnlyDictionary<string, string> bindings,
        int slotIndex,
        out string extracted)
    {
        if (TryExtractFromPrefixes(utterance, bindings, slotIndex, out extracted)) { return true; }
        if (TryExtractFromSuffixes(utterance, bindings, slotIndex, out extracted)) { return true; }
        if (TryExtractFromRegex(utterance, bindings, slotIndex, out extracted)) { return true; }
        if (TryExtractFromCandidates(utterance, bindings, slotIndex, out extracted)) { return true; }
        extracted = string.Empty;
        return false;
    }

    private static bool TryExtractFromPrefixes(string utterance, IReadOnlyDictionary<string, string> bindings, int slotIndex, out string extracted)
    {
        extracted = string.Empty;
        if (!bindings.TryGetValue($"__slot_{slotIndex}_prefixes", out var csv) || string.IsNullOrWhiteSpace(csv)) { return false; }
        foreach (var prefix in csv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TryExtractTokenAfterPrefix(utterance, prefix, out extracted)) { return true; }
        }

        return false;
    }

    private static bool TryExtractFromSuffixes(string utterance, IReadOnlyDictionary<string, string> bindings, int slotIndex, out string extracted)
    {
        extracted = string.Empty;
        if (!bindings.TryGetValue($"__slot_{slotIndex}_suffixes", out var csv) || string.IsNullOrWhiteSpace(csv)) { return false; }
        foreach (var suffix in csv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TryExtractTokenBeforeSuffix(utterance, suffix, out extracted)) { return true; }
        }

        return false;
    }

    private static bool TryExtractFromRegex(string utterance, IReadOnlyDictionary<string, string> bindings, int slotIndex, out string extracted)
    {
        extracted = string.Empty;
        if (!bindings.TryGetValue($"__slot_{slotIndex}_regex", out var pattern)
            || string.IsNullOrWhiteSpace(pattern)
            || string.Equals(pattern, "$a", StringComparison.Ordinal))
        {
            return false;
        }

        var m = Regex.Match(utterance, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!m.Success || !m.Groups["val"].Success) { return false; }
        var candidate = m.Groups["val"].Value.Trim(' ', '.', ',', '!', '?', '"', '\'');
        if (string.IsNullOrWhiteSpace(candidate)) { return false; }
        extracted = candidate;
        return true;
    }

    private static bool TryExtractFromCandidates(string utterance, IReadOnlyDictionary<string, string> bindings, int slotIndex, out string extracted)
    {
        extracted = string.Empty;
        if (!bindings.TryGetValue($"__slot_{slotIndex}_candidates", out var csv) || string.IsNullOrWhiteSpace(csv)) { return false; }
        foreach (var candidate in csv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var idx = utterance.IndexOf(candidate, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) { extracted = utterance.Substring(idx, candidate.Length); return true; }
        }

        return false;
    }

    private static bool TryExtractTokenAfterPrefix(string utterance, string prefix, out string extracted)
    {
        var searchStart = 0;
        while (searchStart < utterance.Length)
        {
            var idx = utterance.IndexOf(prefix, searchStart, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) { break; }
            var atWordBoundary = idx == 0 || !char.IsLetterOrDigit(utterance[idx - 1]);
            var afterPrefix = idx + prefix.Length;
            if (atWordBoundary && afterPrefix < utterance.Length && char.IsWhiteSpace(utterance[afterPrefix]))
            {
                var pos = afterPrefix;
                while (pos < utterance.Length && (char.IsWhiteSpace(utterance[pos]) || utterance[pos] is '"' or '\'')) { pos++; }
                var start = pos;
                while (pos < utterance.Length && IsSlotValueChar(utterance[pos])) { pos++; }
                if (pos > start)
                {
                    extracted = utterance[start..pos].TrimEnd('.', ',', '!', '?', '"', '\'');
                    if (!string.IsNullOrWhiteSpace(extracted)) { return true; }
                }
            }

            searchStart = idx + Math.Max(1, prefix.Length);
        }

        extracted = string.Empty;
        return false;
    }

    private static bool TryExtractTokenBeforeSuffix(string utterance, string suffix, out string extracted)
    {
        var searchStart = 0;
        while (searchStart < utterance.Length)
        {
            var idx = utterance.IndexOf(suffix, searchStart, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) { break; }
            var afterSuffix = idx + suffix.Length;
            var endsWord = afterSuffix >= utterance.Length || !char.IsLetterOrDigit(utterance[afterSuffix]);
            if (idx > 0 && char.IsWhiteSpace(utterance[idx - 1]) && endsWord)
            {
                var end = idx;
                while (end > 0 && (char.IsWhiteSpace(utterance[end - 1]) || utterance[end - 1] is '"' or '\'')) { end--; }
                var start = end;
                while (start > 0 && IsSlotValueChar(utterance[start - 1])) { start--; }
                if (end > start)
                {
                    extracted = utterance[start..end].Trim('.', ',', '!', '?', '"', '\'');
                    if (!string.IsNullOrWhiteSpace(extracted)) { return true; }
                }
            }

            searchStart = idx + Math.Max(1, suffix.Length);
        }

        extracted = string.Empty;
        return false;
    }

    private static bool IsSlotValueChar(char ch) => char.IsLetterOrDigit(ch) || ch is '_' or '.' or '/' or ':' or '@' or '-';
}
