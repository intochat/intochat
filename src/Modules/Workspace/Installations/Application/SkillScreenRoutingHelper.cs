using IntoChat.OS.Contracts.Decisions;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Modules.Apps;

internal static class SkillScreenRoutingHelper
{
    public static async Task<(int Zettels, int Rules)> ImportScreenRoutingExpertiseAsync(
        IResonanceField resonance, SkillBundle bundle, string skillId, string overlayAnchor,
        List<string> mountedScreenKeys, HashSet<string> trackedKnots, HashSet<string> trackedRules, TimeProvider clock, CancellationToken ct)
    {
        if (mountedScreenKeys.Count == 0) { return (0, 0); }
        var synthZettels = new List<GiExportedZettel>();
        var synthRules = new List<GiExportedRule>();
        foreach (var screenKey in mountedScreenKeys)
        {
            var token = SkillOverlayBinder.SanitizeScreenToken(screenKey);
            var screenAnchor = $"screen:{screenKey}";
            string zettelId = $"zettel:screen:{token}", ruleId = $"rule:screen:{token}";
            var hadZettel = trackedKnots.Contains(zettelId) || (bundle.Expertise?.Zettels ?? []).Any(z => string.Equals(z.KnotId, zettelId, StringComparison.OrdinalIgnoreCase));
            trackedKnots.UnionWith([screenAnchor, zettelId, ruleId]);
            trackedRules.Add(ruleId);
            if (!hadZettel)
            {
                synthZettels.Add(new(zettelId, $"DynamicScreen '{screenKey}' for {bundle.Manifest.Title}: {bundle.Manifest.Summary}",
                    KnotModality.StablePattern, screenAnchor, [overlayAnchor, screenAnchor], 0.96f));
            }
            if (!(bundle.Expertise?.Rules ?? []).Any(r => string.Equals(r.RuleId, ruleId, StringComparison.OrdinalIgnoreCase)))
            {
                synthRules.Add(new(ruleId, SkillActivationPipeline.BuildScreenRoutingRuleExpression(screenKey, skillId), 1,
                    [new("screenKey", screenKey), new("skillId", skillId)], 0.98f, 1, [overlayAnchor, screenAnchor]));
            }
        }
        if (synthZettels.Count > 0 || synthRules.Count > 0)
        {
            _ = await resonance.ImportExperienceExpertise(new(overlayAnchor, clock.GetUtcNow().ToUnixTimeMilliseconds(),
                [.. synthZettels], [.. synthRules]), overlayAnchor, ct).ConfigureAwait(false);
        }
        return (synthZettels.Count, synthRules.Count);
    }

    public static CompiledDecisionHead BuildScreenRoutingHead(string skillId, string screenKey, string title, string summary)
    {
        const int dim = ProcrustesCompassAligner.CanonicalDimensions;
        string[] actions = [$"open-screen:{screenKey}"];
        var weights = EmbedDeterministic($"{title} {summary} {screenKey} {skillId}".Trim(), dim);
        var tag = new VectorTag("screen-router-384", 1, "aligned-384", dim, ["screen", "skill"]);
        float[] biases = [0.25f];
        var sha = CompiledDecisionHead.ComputeWeightsSha256(HeadKind.LinearChoice, tag, actions, weights, biases, 1.0f, 0.25f);
        return new($"screen-router:{SkillOverlayBinder.SanitizeScreenToken(screenKey)}", $"screen:{screenKey}", HeadKind.LinearChoice,
            tag, actions, weights, biases, 1.0f, 0.25f, 0.01, true, sha);
    }

    private static float[] EmbedDeterministic(string text, int dim)
    {
        var weights = new float[dim];
        foreach (var raw in text.ToLowerInvariant().Split([' ', '\t', '\r', '\n', ':', '/', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries))
        {
            AccumulateFeature(weights, "w:" + raw, 2.0f);
            var padded = $"<{raw}>";
            for (var i = 0; i <= padded.Length - 3; i++) { AccumulateFeature(weights, padded.Substring(i, 3), 0.75f); }
        }
        SimdOutcomeSlab.NormalizeInPlace(weights);
        return weights;
    }

    private static void AccumulateFeature(float[] vector, string feature, float weight)
    {
        var hash = 2166136261u;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(feature)) { hash = (hash ^ b) * 16777619u; }
        var idx = (int)(hash % (uint)vector.Length);
        var sign = (hash & 0x8000_0000u) != 0 ? -1.0f : 1.0f;
        vector[idx] += sign * weight;
    }
}
