using System.Globalization;
using System.Text;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Modules.AI.Prompts;

internal static class KnotTopologyProjector
{
    public static (string? Block, string[]? PreferredTools) ProjectSettledWave(
        ResonanceArena arena,
        IReadOnlyDictionary<string, ZettelKnotRecord> zettels,
        ResonanceWaveResult wave,
        IReadOnlySet<string>? activeTools = null,
        IReadOnlySet<string>? queryConcepts = null)
    {
        if (wave.ActiveKnots.Count == 0 && wave.Patterns.Count == 0)
        {
            return (null, null);
        }

        var activeMap = wave.ActiveKnots.ToDictionary(static k => k.KnotId, static k => k.Activation, StringComparer.Ordinal);
        var preferredTools = new List<string>();
        var topZettels = RankZettels(arena, zettels, wave.ActiveKnots, activeMap, queryConcepts);
        CollectWaveTools(wave.ActiveKnots, activeTools, preferredTools);

        var topRefs = wave.ActiveKnots
            .Where(static k => k.KnotId.StartsWith("ref:", StringComparison.Ordinal) || k.KnotId.StartsWith("cas:", StringComparison.Ordinal))
            .Where(k => arena.ComputeNetInhibition(k.KnotId, wave.ActiveKnots) > -0.25f)
            .Take(5)
            .ToArray();

        if (topZettels.Length == 0 && topRefs.Length == 0 && preferredTools.Count == 0)
        {
            return (null, null);
        }

        var block = FormatTopologyBlock(topZettels, topRefs, activeTools, preferredTools);
        return (block, preferredTools.Count > 0 ? [.. preferredTools] : null);
    }

    public static string? FilterBlockByActiveTools(string? topologyBlock, IReadOnlySet<string>? activeTools)
    {
        if (string.IsNullOrWhiteSpace(topologyBlock) || activeTools is null)
        {
            return topologyBlock;
        }

        var lines = topologyBlock.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var sb = new StringBuilder(topologyBlock.Length);
        foreach (var line in lines)
        {
            if (line.StartsWith("Tools: ", StringComparison.Ordinal))
            {
                AppendFilteredToolsLine(sb, line["Tools: ".Length..], activeTools);
                continue;
            }

            if (sb.Length > 0)
            {
                sb.AppendLine();
            }

            sb.Append(line);
        }

        return sb.Length == 0 ? null : sb.ToString().TrimEnd();
    }

    private static (ZettelKnotRecord Zettel, float Score)[] RankZettels(
        ResonanceArena arena,
        IReadOnlyDictionary<string, ZettelKnotRecord> zettels,
        IReadOnlyList<(string KnotId, float Activation)> activeKnots,
        Dictionary<string, float> activeMap,
        IReadOnlySet<string>? queryConcepts)
    {
        var ranked = new List<(ZettelKnotRecord Zettel, float Score)>();
        foreach (var (knotId, zettel) in zettels)
        {
            activeMap.TryGetValue(knotId, out var directAct);
            if (arena.ComputeNetInhibition(knotId, activeKnots) <= -0.25f)
            {
                continue;
            }

            var (tiedActivation, tiedHits) = SumTiedActivations(zettel.TiedKnotIds, activeMap);
            var queryHits = queryConcepts is { Count: > 0 } ? CountQueryConceptHits(zettel.TiedKnotIds, queryConcepts) : 0;
            var score = ((directAct * 0.65f) + (MathF.Min(3, tiedHits) * 0.15f) + (tiedActivation * 0.10f) + (MathF.Min(6, queryHits) * 0.25f))
                        * Math.Clamp(zettel.QualityScore, 0.4f, 1.35f);
            if (score >= 0.24f)
            {
                ranked.Add((zettel, score));
            }
        }

        return [.. ranked.OrderByDescending(static x => x.Score).Take(4)];
    }

    private static int CountQueryConceptHits(string[] tiedIds, IReadOnlySet<string> queryConcepts)
    {
        var hits = 0;
        foreach (var tied in tiedIds)
        {
            if (queryConcepts.Contains(tied)) { hits++; }
        }
        return hits;
    }

    private static (float Activation, int Hits) SumTiedActivations(string[] tiedIds, Dictionary<string, float> activeMap)
    {
        var activation = 0f;
        var hits = 0;
        foreach (var tied in tiedIds)
        {
            if (activeMap.TryGetValue(tied, out var ta) && ta >= 0.25f)
            {
                activation += ta;
                hits++;
            }
        }

        return (activation, hits);
    }

    private static void CollectWaveTools(
        IReadOnlyList<(string KnotId, float Activation)> activeKnots,
        IReadOnlySet<string>? activeTools,
        List<string> preferredTools)
    {
        foreach (var (knotId, _) in activeKnots)
        {
            if (knotId.StartsWith("tool:", StringComparison.Ordinal))
            {
                AddToolIfAllowed(knotId["tool:".Length..], activeTools, preferredTools);
            }
        }
    }

    private static string FormatTopologyBlock(
        (ZettelKnotRecord Zettel, float Score)[] topZettels,
        (string KnotId, float Activation)[] topRefs,
        IReadOnlySet<string>? activeTools,
        List<string> preferredTools)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[Resonant Knot Topology]");
        foreach (var (z, score) in topZettels)
        {
            foreach (var tied in z.TiedKnotIds)
            {
                if (tied.StartsWith("tool:", StringComparison.Ordinal))
                {
                    AddToolIfAllowed(tied["tool:".Length..], activeTools, preferredTools);
                }
            }

            sb.AppendLine(CultureInfo.InvariantCulture, $"- ({score:F2}) [{z.KnotId}] {z.Summary}");
        }

        if (topRefs.Length > 0)
        {
            sb.Append("Refs: ").AppendLine(string.Join(", ", topRefs.Select(static r => $"{r.KnotId}({r.Activation:F2})")));
        }

        if (preferredTools.Count > 0)
        {
            sb.Append("Tools: ").AppendLine(string.Join(" -> ", preferredTools.Take(5)));
        }

        return sb.ToString().TrimEnd();
    }

    private static void AppendFilteredToolsLine(StringBuilder sb, string rawTools, IReadOnlySet<string> activeTools)
    {
        var filtered = rawTools
            .Split(" -> ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => IsToolAllowed(t, activeTools))
            .ToArray();
        if (filtered.Length == 0)
        {
            return;
        }

        if (sb.Length > 0)
        {
            sb.AppendLine();
        }

        sb.Append("Tools: ").Append(string.Join(" -> ", filtered));
    }

    private static void AddToolIfAllowed(string toolName, IReadOnlySet<string>? activeTools, List<string> preferredTools)
    {
        if (!string.IsNullOrWhiteSpace(toolName)
            && IsToolAllowed(toolName, activeTools)
            && !preferredTools.Contains(toolName, StringComparer.Ordinal))
        {
            preferredTools.Add(toolName);
        }
    }

    private static bool IsToolAllowed(string toolName, IReadOnlySet<string>? activeTools)
        => activeTools is null || activeTools.Contains(toolName);
}
