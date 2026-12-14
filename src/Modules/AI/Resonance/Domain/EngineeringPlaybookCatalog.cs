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
            var lexicalMatches = 0;
            var waveMatches = 0;
            foreach (var trig in pb.TriggerConcepts)
            {
                var clean = trig.StartsWith("concept:", StringComparison.Ordinal) ? trig["concept:".Length..] : trig;
                if (clean.Length <= 2)
                {
                    // Short 2-char triggers (e.g. "pr", "cs", "ui") must match whole tokenized words, never substring inside "preferences"!
                    if (keywords.Contains(clean) || ContainsWholeWord(utterance, clean))
                    {
                        lexicalMatches++;
                    }
                }
                else if (keywords.Contains(clean) || utterance.Contains(clean, StringComparison.OrdinalIgnoreCase))
                {
                    lexicalMatches++;
                }
                else if (activeMap.TryGetValue($"concept:{clean.ToLowerInvariant()}", out var cAct) && cAct >= 0.35f)
                {
                    waveMatches++;
                }
            }

            if (directAct < 0.22f && lexicalMatches == 0 && waveMatches == 0)
            {
                continue;
            }

            // Weight direct utterance lexical trigger overlap higher than ambient Graph B hub co-activation so 90+ playbook
            // catalogs always wake the exact domain playbook (e.g. Settings/FigCraft vs PR Reviewer vs Contracts DAG)!
            var totalScore = ((lexicalMatches * 0.48f) + (MathF.Min(3, waveMatches) * 0.14f) + (directAct * 0.45f))
                * Math.Clamp(pb.QualityScore, 0.5f, 1.35f);
            if (totalScore >= 0.32f)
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

    private static bool ContainsWholeWord(string text, string word)
    {
        var idx = 0;
        while ((idx = text.IndexOf(word, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var startOk = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]);
            var after = idx + word.Length;
            var endOk = after >= text.Length || !char.IsLetterOrDigit(text[after]);
            if (startOk && endOk)
            {
                return true;
            }

            idx = after;
        }

        return false;
    }
}
