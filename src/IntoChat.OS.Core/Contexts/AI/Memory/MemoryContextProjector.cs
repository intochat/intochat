using System.Text;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// One formatter for the pre-turn memory/context block. <see cref="BrainMemoryNeuron.AssembleTurnPack"/>,
/// <see cref="Agents.AgentTurnEngineNeuron"/>, <see cref="Voice.VoiceContextAssembler"/>, and
/// <see cref="Resonance.Application.ResonanceFieldNeuron"/> used to each render rules, preferences, and recall
/// with divergent copies; they now gather scope-aware inputs and call this projector.
/// </summary>
internal static class MemoryContextProjector
{
    /// <summary>
    /// The memory scopes a turn reads for <paramref name="activeScope"/>: its <see cref="MemoryScope.ReadLattice"/> keys,
    /// falling back to the owner baseline when the requested scope is not a canonical scope key.
    /// </summary>
    public static string[] ReadScopes(string? activeScope)
    {
        var lattice = MemoryScope.FromMethodScope(activeScope).ReadLattice();
        return [.. lattice.Select(static scope => scope.ToString())];
    }

    /// <summary>The primary scope a scoped read starts from (<c>owner</c> maps to the brain baseline).</summary>
    public static string PrimaryScope(string? activeScope)
    {
        if (string.IsNullOrWhiteSpace(activeScope))
        {
            return IMemory.DefaultKey;
        }

        return MemoryScope.TryParseKey(activeScope.Trim(), out var scope) ? scope.ToString() : IMemory.DefaultKey;
    }

    public static BrainMemoryTurnPack Project(
        MemoryRecallPack? pack,
        PersonalTurnContext? personal,
        string? userSlice,
        int limit)
    {
        var bounded = Math.Clamp(limit, 1, 20);

        var standingRules = (pack?.OwnerRules ?? [])
            .Where(static r => !string.IsNullOrWhiteSpace(r.Body))
            .Select(static r => r.Body.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var learnedPrefs = new List<string>();
        if (!string.IsNullOrWhiteSpace(userSlice))
        {
            foreach (var line in userSlice.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                learnedPrefs.Add(line.TrimStart('-', ' '));
            }
        }
        if (personal?.LearnedPreferences is { Length: > 0 } graphPrefs)
        {
            foreach (var pref in graphPrefs)
            {
                if (!string.IsNullOrWhiteSpace(pref) && !learnedPrefs.Any(existing => existing.Contains(pref, StringComparison.OrdinalIgnoreCase)))
                {
                    learnedPrefs.Add(pref.Trim());
                }
            }
        }

        var recallLines = new List<string>();
        if (pack?.RecalledItems is { Length: > 0 } items)
        {
            foreach (var hit in items)
            {
                if (!string.IsNullOrWhiteSpace(hit.Text))
                {
                    recallLines.Add("- " + hit.Text.Trim());
                }
            }
        }
        if (personal?.GraphContextLines is { Length: > 0 } graphLines)
        {
            foreach (var line in graphLines)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    recallLines.Add("- [Graph] " + line.Trim());
                }
            }
        }
        if (personal?.EpisodicHits is { Length: > 0 } epHits)
        {
            foreach (var hit in epHits)
            {
                var datePrefix = hit.OccurredAt is { } ts ? $"[{ts:yyyy-MM-dd HH:mm}] " : string.Empty;
                var idTag = !string.IsNullOrWhiteSpace(hit.MemoryId) ? $" (memoryId={hit.MemoryId})" : string.Empty;
                var line = $"- {datePrefix}[{hit.Kind}{idTag}] {hit.Title}: {hit.Snippet}".Trim();
                if (!recallLines.Contains(line, StringComparer.Ordinal))
                {
                    recallLines.Add(line);
                }
            }
        }

        var sb = new StringBuilder();
        if (standingRules.Length > 0)
        {
            sb.AppendLine("Standing owner rules (always follow):");
            foreach (var rule in standingRules)
            {
                sb.Append("- ").AppendLine(rule);
            }
        }

        if (learnedPrefs.Count > 0)
        {
            if (sb.Length > 0) { sb.AppendLine(); }
            sb.AppendLine("Learned owner profile & preferences:");
            foreach (var pref in learnedPrefs.Take(12))
            {
                sb.Append("- ").AppendLine(pref);
            }
        }

        if (recallLines.Count > 0)
        {
            if (sb.Length > 0) { sb.AppendLine(); }
            sb.AppendLine("Relevant personal memory (conversations, calls, meetings):");
            foreach (var line in recallLines.Take(bounded))
            {
                sb.AppendLine(line);
            }
        }

        return new BrainMemoryTurnPack(
            StandingRules: standingRules,
            LearnedPreferences: [.. learnedPrefs.Take(12)],
            RecalledLines: [.. recallLines.Take(bounded)],
            FormattedInstructionsBlock: sb.ToString().Trim());
    }

    /// <summary>Appends the non-empty projected block to a voice instruction builder.</summary>
    public static void AppendBlock(StringBuilder sb, string? formattedBlock)
    {
        ArgumentNullException.ThrowIfNull(sb);
        if (!string.IsNullOrWhiteSpace(formattedBlock))
        {
            sb.AppendLine().AppendLine().Append(formattedBlock);
        }
    }
}
