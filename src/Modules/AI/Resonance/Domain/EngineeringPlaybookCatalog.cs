using System.Globalization;
using System.Text;
using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

/// <summary>
/// Pure DDD service evaluating resonant <see cref="EngineeringPlaybook"/> activation over a settled <see cref="ResonanceWaveResult"/>.
/// </summary>
internal static class EngineeringPlaybookCatalog
{
    public static (string? Block, string[]? PreferredTools) ResolveResonantContext(
        ICollection<EngineeringPlaybook> playbooks,
        ResonanceWaveResult wave,
        string utterance)
    {
        if (playbooks.Count == 0)
        {
            return (null, null);
        }

        var activeMap = wave.ActiveNodes.ToDictionary(static n => n.NodeId, static n => n.Activation, StringComparer.Ordinal);
        var keywords = ConceptTokenizer.ExtractKeywords(utterance).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scored = new List<(EngineeringPlaybook Playbook, float Score)>();

        foreach (var pb in playbooks)
        {
            activeMap.TryGetValue(pb.PlaybookId, out var directAct);
            var conceptMatches = 0;
            foreach (var trig in pb.TriggerConcepts)
            {
                var clean = trig.StartsWith("concept:", StringComparison.Ordinal) ? trig["concept:".Length..] : trig;
                if (keywords.Contains(clean) || utterance.Contains(clean, StringComparison.OrdinalIgnoreCase))
                {
                    conceptMatches++;
                }
                else if (activeMap.TryGetValue($"concept:{clean.ToLowerInvariant()}", out var cAct) && cAct >= 0.25f)
                {
                    conceptMatches++;
                }
            }

            if (directAct < 0.18f && conceptMatches == 0)
            {
                continue;
            }

            var totalScore = (directAct * 0.65f + MathF.Min(1.0f, conceptMatches * 0.30f)) * Math.Clamp(pb.QualityScore, 0.5f, 1.5f);
            if (totalScore >= 0.28f)
            {
                scored.Add((pb, totalScore));
            }
        }

        if (scored.Count == 0)
        {
            return (null, null);
        }

        var top = scored.OrderByDescending(static s => s.Score).Take(2).ToArray();
        var sb = new StringBuilder();
        sb.AppendLine("Graph B Resonant Engineering & Design Playbooks (woken in <10ms from GI memory):");
        var preferredTools = new List<string>();

        foreach (var (pb, score) in top)
        {
            sb.Append(CultureInfo.InvariantCulture, $"- [{pb.Title}] (resonance={score:F2}): ");
            if (pb.OrderedToolRecipe.Length > 0)
            {
                sb.Append("Tool recipe: ").Append(string.Join(" -> ", pb.OrderedToolRecipe)).Append(". ");
                foreach (var t in pb.OrderedToolRecipe)
                {
                    if (!preferredTools.Contains(t, StringComparer.Ordinal))
                    {
                        preferredTools.Add(t);
                    }
                }
            }

            if (pb.TargetFilesAndArtifacts.Length > 0)
            {
                sb.Append("Key files/artifacts: ").Append(string.Join(", ", pb.TargetFilesAndArtifacts)).Append(". ");
            }

            if (pb.StandingConstraints.Length > 0)
            {
                sb.Append("Mandatory invariants: ").Append(string.Join(" | ", pb.StandingConstraints));
            }

            sb.AppendLine();
        }

        return (sb.ToString().TrimEnd(), preferredTools.Count > 0 ? [.. preferredTools] : null);
    }
}
