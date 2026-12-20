using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal sealed record SynthesizedRuleCandidate(RuleExpression Rule, string[] GovernedKnots);

public static class EpisodeClusterRuleSynthesizer
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "that", "this", "from", "please", "show", "could", "would", "about", "into", "your",
    };

    public static readonly string[] DefaultCounterfactualFoils =
    [
        "unrelated neutral baseline probe",
        "what is the weather in tokyo tomorrow morning",
        "summarize my grocery list for friday dinner",
        "translate hello world into spanish and french",
        "draft a birthday message for my colleague",
        "calculate the mortgage payment on a thirty year loan",
        "book a table for two at an italian restaurant",
        "how do you brew pour over coffee at home",
        "recommend a classic science fiction novel to read",
        "remind me to water the houseplants on sunday",
        "convert forty two kilometers into miles",
        "explain photosynthesis in simple terms",
        "list five stretching exercises for lower back pain",
        "write a short haiku about autumn rain",
        "what time zone is lisbon portugal currently in",
        "compare olive oil and avocado oil for roasting",
        "help me pack a carry on bag for a weekend trip",
        "describe the history of the printing press",
        "what are the primary colors in additive light",
        "suggest a quiet jazz playlist for reading",
        "how many tablespoons are in half a cup",
        "outline a beginner ten minute meditation routine",
        "tell me a fun fact about deep sea octopuses",
        "what is the capital city of iceland",
        "give me three tips for better sleep hygiene",
        "explain how rainbows form after a thunderstorm",
        "plan a three day hiking itinerary in the alps",
        "how do you tune a standard six string guitar",
        "list common indoor herbs that grow on windowsills",
        "what is the boiling point of water at high altitude",
        "summarize the rules of chess for a child",
        "suggest a healthy breakfast with oats and berries",
    ];

    internal static IReadOnlyList<SynthesizedRuleCandidate> SynthesizeCandidates(BrainMindAggregate mind, int minClusterEpisodes)
    {
        var threshold = Math.Max(2, minClusterEpisodes);
        var groups = mind.Episodes
            .Where(static ep => ep is not null
                && ep.ToolCalls is { Count: >= 1 and <= 4 }
                && ep.ToolCalls.All(static t => !string.IsNullOrWhiteSpace(t.ToolName))
                && !string.IsNullOrWhiteSpace(ep.Utterance))
            .GroupBy(static ep => BuildToolSignature(ep.ToolCalls), StringComparer.Ordinal);

        var results = new List<SynthesizedRuleCandidate>();
        foreach (var group in groups)
        {
            var cluster = group.ToArray();
            if (cluster.Length < threshold) { continue; }
            var ruleId = $"rule:cluster:{ComputeShortHash(group.Key)}";
            if (mind.Arena.Rules.ContainsKey(ruleId)) { continue; }
            if (TryBuildCandidate(ruleId, cluster) is { } candidate)
            {
                results.Add(candidate);
            }
        }

        return results;
    }

    internal static async ValueTask<(bool Passed, string? CompiledSha256)> VerifyAgainst32FoilsAsync(
        BrainMindAggregate mind,
        RuleExpression candidate,
        CancellationToken ct)
    {
        var (valid, sha, _) = await mind.RuleEvaluator.ValidateAndCompileAsync(candidate, ct);
        if (!valid || string.IsNullOrEmpty(sha)) { return (false, null); }

        var emptyFrontier = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var foil in DefaultCounterfactualFoils)
        {
            var probe = await mind.RuleEvaluator.EvaluateRuleInJailAsync(candidate, foil, emptyFrontier, timeoutMs: 50, ct: ct);
            if (probe is not { Succeeded: true, Abstained: true })
            {
                return (false, null);
            }
        }

        return (true, sha);
    }

    private static SynthesizedRuleCandidate? TryBuildCandidate(string ruleId, CognitiveEpisodeTrace[] cluster)
    {
        var anchors = ExtractSharedAnchors(cluster);
        if (anchors.Length == 0) { return null; }

        var exemplar = cluster[0];
        var bindings = BuildBindings(exemplar, anchors);
        var rule = new RuleExpression(ruleId, "true", 0L, bindings, 0.92f, 1, string.Empty, 0.95f);
        var governedKnots = ExtractGovernedKnots(cluster);
        return new SynthesizedRuleCandidate(rule, governedKnots);
    }

    private static Dictionary<string, string> BuildBindings(CognitiveEpisodeTrace exemplar, string[] anchors)
    {
        var bindings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["anchors"] = string.Join('|', anchors),
        };

        if (exemplar.ToolCalls.Count == 1)
        {
            var call = exemplar.ToolCalls[0];
            bindings["__synthesized_tool"] = call.ToolName;
            bindings["__synthesized_args_template"] = string.IsNullOrWhiteSpace(call.ArgumentsJson) ? "{}" : call.ArgumentsJson;
            bindings["__synthesized_reply_template"] = string.IsNullOrWhiteSpace(exemplar.ReplyText) ? $"Executed {call.ToolName}." : exemplar.ReplyText;
            return bindings;
        }

        bindings["__synthesized_step_count"] = exemplar.ToolCalls.Count.ToString(CultureInfo.InvariantCulture);
        bindings["__synthesized_reply_template"] = string.IsNullOrWhiteSpace(exemplar.ReplyText) ? "Completed workflow." : exemplar.ReplyText;
        for (var i = 0; i < exemplar.ToolCalls.Count; i++)
        {
            bindings[$"__step_{i}_tool"] = exemplar.ToolCalls[i].ToolName;
            bindings[$"__step_{i}_args"] = string.IsNullOrWhiteSpace(exemplar.ToolCalls[i].ArgumentsJson) ? "{}" : exemplar.ToolCalls[i].ArgumentsJson;
        }

        return bindings;
    }

    private static string[] ExtractSharedAnchors(CognitiveEpisodeTrace[] cluster)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var ep in cluster)
        {
            foreach (var token in Tokenize(ep.Utterance))
            {
                counts[token] = counts.TryGetValue(token, out var c) ? c + 1 : 1;
            }
        }

        var minSupport = Math.Max(2, (cluster.Length + 1) / 2);
        return counts
            .Where(kv => kv.Value >= minSupport)
            .OrderByDescending(static kv => kv.Value)
            .ThenByDescending(static kv => kv.Key.Length)
            .Take(6)
            .Select(static kv => kv.Key)
            .ToArray();
    }

    private static HashSet<string> Tokenize(string utterance)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = utterance.Split([' ', '\t', '\r', '\n', ',', '.', '?', '!', ':', ';', '/', '-', '_', '"', '\''], StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (part.Length >= 4 && !StopWords.Contains(part))
            {
                set.Add(part.ToLowerInvariant());
            }
        }

        return set;
    }

    private static string[] ExtractGovernedKnots(CognitiveEpisodeTrace[] cluster)
    {
        var knots = cluster
            .SelectMany(static ep => ep.ActiveKnotIds ?? [])
            .Where(static k => !string.IsNullOrWhiteSpace(k) && (k.StartsWith("knot:", StringComparison.Ordinal) || k.StartsWith("tool:", StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal)
            .Take(16)
            .ToArray();
        return knots.Length > 0 ? knots : ["knot:root"];
    }

    private static string BuildToolSignature(IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)>? calls)
        => calls is not { Count: > 0 } ? string.Empty : string.Join('|', calls.Where(static c => !string.IsNullOrWhiteSpace(c.ToolName)).Select(static c => c.ToolName.Trim().ToLowerInvariant()));

    private static string ComputeShortHash(string value)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..12];
}
