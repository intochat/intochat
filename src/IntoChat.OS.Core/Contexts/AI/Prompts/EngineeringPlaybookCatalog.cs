using System.Globalization;
using System.Text;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Domain;

namespace IntoChat.OS.Modules.AI.Prompts;

/// <summary>
/// Pure domain-agnostic topology projector (<c>doc2 §2.1 &amp; STE-100</c>):
/// projects settled <see cref="ResonanceWaveResult"/> Knots, <see cref="StablePattern"/>s, and
/// <see cref="ZettelKnotRecord"/>s into a compact, zero-filler <c>[Resonant Knot Topology]</c> block
/// with code-enforced <c>activeTools</c> intersection so zero unmounted or stale tool names ever enter the prompt.
/// </summary>
internal static class KnotTopologyProjector
{
    public static (string? Block, string[]? PreferredTools) ProjectSettledWave(
        ResonanceArena arena,
        IReadOnlyDictionary<string, ZettelKnotRecord> zettels,
        ResonanceWaveResult wave,
        IReadOnlySet<string>? activeTools = null)
    {
        if (wave.ActiveKnots.Count == 0 && wave.Patterns.Count == 0)
        {
            return (null, null);
        }

        var activeMap = wave.ActiveKnots.ToDictionary(static k => k.KnotId, static k => k.Activation, StringComparer.Ordinal);
        var preferredTools = new List<string>();
        var rankedZettels = new List<(ZettelKnotRecord Zettel, float Score)>();

        foreach (var (knotId, zettel) in zettels)
        {
            activeMap.TryGetValue(knotId, out var directAct);
            var netInh = arena.ComputeNetInhibition(knotId, wave.ActiveKnots);
            if (netInh <= -0.25f)
            {
                continue;
            }

            var tiedActivation = 0f;
            var tiedHits = 0;
            foreach (var tied in zettel.TiedKnotIds)
            {
                if (activeMap.TryGetValue(tied, out var ta) && ta >= 0.25f)
                {
                    tiedActivation += ta;
                    tiedHits++;
                }
            }

            var score = ((directAct * 0.65f) + (MathF.Min(3, tiedHits) * 0.15f) + (tiedActivation * 0.10f))
                        * Math.Clamp(zettel.QualityScore, 0.4f, 1.35f);
            if (score >= 0.24f)
            {
                rankedZettels.Add((zettel, score));
            }
        }

        foreach (var (knotId, _) in wave.ActiveKnots)
        {
            if (knotId.StartsWith("tool:", StringComparison.Ordinal))
            {
                var toolName = knotId["tool:".Length..];
                if (!string.IsNullOrWhiteSpace(toolName)
                    && IsToolAllowed(toolName, activeTools)
                    && !preferredTools.Contains(toolName, StringComparer.Ordinal))
                {
                    preferredTools.Add(toolName);
                }
            }
        }

        var topZettels = rankedZettels.OrderByDescending(static x => x.Score).Take(3).ToArray();
        var topRefs = wave.ActiveKnots
            .Where(static k => k.KnotId.StartsWith("ref:", StringComparison.Ordinal) || k.KnotId.StartsWith("cas:", StringComparison.Ordinal))
            .Where(k => arena.ComputeNetInhibition(k.KnotId, wave.ActiveKnots) > -0.25f)
            .Take(5)
            .ToArray();

        if (topZettels.Length == 0 && topRefs.Length == 0 && preferredTools.Count == 0)
        {
            return (null, null);
        }

        var sb = new StringBuilder();
        sb.AppendLine("[Resonant Knot Topology]");
        foreach (var (z, score) in topZettels)
        {
            foreach (var tied in z.TiedKnotIds)
            {
                if (tied.StartsWith("tool:", StringComparison.Ordinal))
                {
                    var t = tied["tool:".Length..];
                    if (!string.IsNullOrWhiteSpace(t)
                        && IsToolAllowed(t, activeTools)
                        && !preferredTools.Contains(t, StringComparer.Ordinal))
                    {
                        preferredTools.Add(t);
                    }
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

        return (sb.ToString().TrimEnd(), preferredTools.Count > 0 ? [.. preferredTools] : null);
    }

    /// <summary>
    /// Filters any <c>Tools: ...</c> line in an already-projected topology block against the mounted
    /// <paramref name="activeTools"/> set so zero unmounted or stale tool names enter the final prompt.
    /// </summary>
    public static string? FilterBlockByActiveTools(string? topologyBlock, IReadOnlySet<string>? activeTools)
    {
        if (string.IsNullOrWhiteSpace(topologyBlock) || activeTools is null)
        {
            return topologyBlock;
        }

        var lines = topologyBlock.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var sb = new StringBuilder(topologyBlock.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith("Tools: ", StringComparison.Ordinal))
            {
                var filtered = line["Tools: ".Length..]
                    .Split(" -> ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(t => IsToolAllowed(t, activeTools))
                    .ToArray();
                if (filtered.Length > 0)
                {
                    if (sb.Length > 0)
                    {
                        sb.AppendLine();
                    }

                    sb.Append("Tools: ").Append(string.Join(" -> ", filtered));
                }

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

    private static bool IsToolAllowed(string toolName, IReadOnlySet<string>? activeTools)
        => activeTools is null || activeTools.Contains(toolName);
}
