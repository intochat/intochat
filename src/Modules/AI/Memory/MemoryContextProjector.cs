using System.Text;

namespace IntoChat.OS.Modules.AI.Memory;

internal static class MemoryContextProjector
{
    public static string[] ReadScopes(string? activeScope)
        => [.. MemoryScope.FromMethodScope(activeScope).ReadLattice().Select(static scope => scope.ToString())];

    public static string PrimaryScope(string? activeScope)
        => !string.IsNullOrWhiteSpace(activeScope) && MemoryScope.TryParseKey(activeScope.Trim(), out var scope)
            ? scope.ToString()
            : IMemory.DefaultKey;

    public static BrainMemoryTurnPack Project(MemoryRecallPack? pack, PersonalTurnContext? personal, string? userSlice, int limit)
    {
        var bounded = Math.Clamp(limit, 1, 20);
        var standingRules = (pack?.OwnerRules ?? [])
            .Where(static r => !string.IsNullOrWhiteSpace(r.Body)).Select(static r => r.Body.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        var learnedPrefs = CollectLearnedPrefs(userSlice, personal?.LearnedPreferences);
        var recallLines = CollectRecallLines(pack, personal);
        var formatted = FormatTurnBlock(standingRules, learnedPrefs, recallLines, bounded);

        return new BrainMemoryTurnPack(standingRules, [.. learnedPrefs.Take(12)], [.. recallLines.Take(bounded)], formatted);
    }

    public static void AppendBlock(StringBuilder sb, string? formattedBlock)
    {
        ArgumentNullException.ThrowIfNull(sb);
        if (!string.IsNullOrWhiteSpace(formattedBlock)) { sb.AppendLine().AppendLine().Append(formattedBlock); }
    }

    private static List<string> CollectLearnedPrefs(string? userSlice, string[]? graphPrefs)
    {
        var learned = new List<string>();
        foreach (var line in (userSlice ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            learned.Add(line.TrimStart('-', ' '));
        }
        foreach (var pref in graphPrefs ?? [])
        {
            if (!string.IsNullOrWhiteSpace(pref) && !learned.Any(e => e.Contains(pref, StringComparison.OrdinalIgnoreCase)))
            {
                learned.Add(pref.Trim());
            }
        }
        return learned;
    }

    private static List<string> CollectRecallLines(MemoryRecallPack? pack, PersonalTurnContext? personal)
    {
        var lines = new List<string>();
        foreach (var hit in pack?.RecalledItems ?? []) { if (!string.IsNullOrWhiteSpace(hit.Text)) { lines.Add("- " + hit.Text.Trim()); } }
        foreach (var line in personal?.GraphContextLines ?? []) { if (!string.IsNullOrWhiteSpace(line)) { lines.Add("- [Graph] " + line.Trim()); } }
        foreach (var hit in personal?.EpisodicHits ?? [])
        {
            var datePrefix = hit.OccurredAt is { } ts ? $"[{ts:yyyy-MM-dd HH:mm}] " : string.Empty;
            var idTag = !string.IsNullOrWhiteSpace(hit.MemoryId) ? $" (memoryId={hit.MemoryId})" : string.Empty;
            var line = $"- {datePrefix}[{hit.Kind}{idTag}] {hit.Title}: {hit.Snippet}".Trim();
            if (!lines.Contains(line, StringComparer.Ordinal)) { lines.Add(line); }
        }
        return lines;
    }

    private static string FormatTurnBlock(string[] standingRules, List<string> learnedPrefs, List<string> recallLines, int bounded)
    {
        var sb = new StringBuilder();
        if (standingRules.Length > 0)
        {
            sb.AppendLine("Standing owner rules (always follow):");
            foreach (var rule in standingRules) { sb.Append("- ").AppendLine(rule); }
        }
        if (learnedPrefs.Count > 0)
        {
            if (sb.Length > 0) { sb.AppendLine(); }
            sb.AppendLine("Learned owner profile & preferences:");
            foreach (var pref in learnedPrefs.Take(12)) { sb.Append("- ").AppendLine(pref); }
        }
        if (recallLines.Count > 0)
        {
            if (sb.Length > 0) { sb.AppendLine(); }
            sb.AppendLine("Relevant personal memory (conversations, calls, meetings):");
            foreach (var line in recallLines.Take(bounded)) { sb.AppendLine(line); }
        }
        return sb.ToString().Trim();
    }
}
