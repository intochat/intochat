using System.Text;

namespace IntoChat.Graph;

public sealed record VerifiedSystem2Episode(
    string EpisodeId,
    string IntentKey,
    string SignalTypeName,
    IReadOnlyList<string> CueKnotIds,
    string GroundedReplyTemplate,
    VerificationReward Reward,
    int System2TokensConsumed);

public sealed record CrystallizedSkillArtifact(
    string SkillId,
    string RuleId,
    string IntentKey,
    string CSharpScriptSource,
    string GherkinFeatureSpec,
    IReadOnlyList<string> TriggerCueKnotIds,
    int SupportingEpisodeCount,
    float MeanVerificationScore,
    DateTimeOffset CrystallizedAtUtc);

public sealed class SkillCrystallizer(TimeProvider? timeProvider = null)
{
    public const float DefaultReflexWeight = 0.92f;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public IReadOnlyList<CrystallizedSkillArtifact> Crystallize(
        ResonanceArena arena,
        IReadOnlyList<VerifiedSystem2Episode> episodes,
        int minEpisodes = 2)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(episodes);

        var threshold = Math.Max(1, minEpisodes);
        var clusters = ClusterVerifiedEpisodes(episodes);
        var now = _timeProvider.GetUtcNow();
        var artifacts = new List<CrystallizedSkillArtifact>(clusters.Count);

        foreach (var (intentKey, cluster) in clusters)
        {
            if (cluster.Count < threshold) { continue; }
            var artifact = BuildAndRegisterSkill(arena, intentKey, cluster, now);
            artifacts.Add(artifact);
        }

        return artifacts;
    }

    private static Dictionary<string, List<VerifiedSystem2Episode>> ClusterVerifiedEpisodes(
        IReadOnlyList<VerifiedSystem2Episode> episodes)
    {
        var clusters = new Dictionary<string, List<VerifiedSystem2Episode>>(StringComparer.Ordinal);
        for (var i = 0; i < episodes.Count; i++)
        {
            var ep = episodes[i];
            if (!ep.Reward.IsTrustedSource || ep.Reward.Value < 0.5f || string.IsNullOrWhiteSpace(ep.IntentKey)) { continue; }
            if (!clusters.TryGetValue(ep.IntentKey, out var list)) { clusters[ep.IntentKey] = list = []; }
            list.Add(ep);
        }
        return clusters;
    }

    private static CrystallizedSkillArtifact BuildAndRegisterSkill(
        ResonanceArena arena,
        string intentKey,
        List<VerifiedSystem2Episode> cluster,
        DateTimeOffset now)
    {
        var exemplar = cluster[0];
        var cues = ExtractDistinctCues(cluster);
        var meanScore = cluster.Average(static e => e.Reward.Value);
        var slug = SanitizeSlug(intentKey);
        var skillId = $"skill:{slug}";
        var ruleId = $"rule:{slug}";
        var script = GenerateReactiveCSharpScript(skillId, exemplar.SignalTypeName, exemplar.GroundedReplyTemplate, now);
        var gherkin = GenerateGherkinSpec(intentKey, exemplar.SignalTypeName, cues, exemplar.GroundedReplyTemplate, now);

        RegisterSystemOneReflex(arena, ruleId, intentKey, script, cues, meanScore, now.ToUnixTimeMilliseconds());

        return new CrystallizedSkillArtifact(
            skillId, ruleId, intentKey, script, gherkin, cues, cluster.Count, meanScore, now);
    }

    private static void RegisterSystemOneReflex(
        ResonanceArena arena,
        string ruleId,
        string intentKey,
        string script,
        IReadOnlyList<string> cues,
        float meanScore,
        long seed)
    {
        var ruleIdx = arena.EnsureKnot(ruleId, KnotKind.Rule, hierarchyLevel: 1, timestampUnixMs: seed);
        for (var i = 0; i < cues.Count; i++)
        {
            var cueIdx = arena.EnsureKnot(cues[i], KnotKind.Sensory, timestampUnixMs: seed);
            HebbianPlasticity.UpsertDirectedEdge(arena, cueIdx, ruleIdx, DefaultReflexWeight);
            HebbianPlasticity.EnforceRowExcitatoryBudget(arena, cueIdx);
        }

        var rule = new RuleExpression(
            RuleId: ruleId,
            CSharpExpressionSource: script,
            Seed: seed,
            ContextBindings: new Dictionary<string, string>(StringComparer.Ordinal) { ["intent"] = intentKey },
            Score: Math.Clamp(meanScore, 0.5f, 1.0f),
            HierarchyLevel: 1,
            VerificationScore: meanScore);
        arena.RegisterRuleNode(rule, cues);
    }

    private static string[] ExtractDistinctCues(List<VerifiedSystem2Episode> cluster)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < cluster.Count; i++)
        {
            var cues = cluster[i].CueKnotIds;
            for (var j = 0; j < cues.Count; j++)
            {
                if (!string.IsNullOrWhiteSpace(cues[j])) { set.Add(cues[j]); }
            }
        }

        var result = set.ToArray();
        Array.Sort(result, StringComparer.Ordinal);
        return result;
    }

    private static string GenerateReactiveCSharpScript(
        string skillId, string signalTypeName, string replyTemplate, DateTimeOffset now)
    {
        var escapedReply = replyTemplate.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        return new StringBuilder()
            .AppendLine($"// Crystallized autonomous reflex '{skillId}' at {now:O}")
            .AppendLine($"Brain.On<{signalTypeName}>(static (signal, ctx) =>")
            .AppendLine("{")
            .AppendLine($"    ctx.EmitReply(\"{escapedReply}\");")
            .AppendLine("});")
            .ToString();
    }

    private static string GenerateGherkinSpec(
        string intentKey, string signalTypeName, IReadOnlyList<string> cues, string replyTemplate, DateTimeOffset now)
    {
        var cueList = string.Join(", ", cues);
        return new StringBuilder()
            .AppendLine($"Feature: Autonomous System-1 reflex for {intentKey}")
            .AppendLine($"  # Crystallized at {now:O}")
            .AppendLine($"  Scenario: Reflex fires deterministically on {signalTypeName}")
            .AppendLine($"    Given the resonance arena has cues [{cueList}]")
            .AppendLine($"    When signal {signalTypeName} arrives")
            .AppendLine($"    Then the reflex emits \"{replyTemplate}\" with zero LLM escalation")
            .ToString();
    }

    private static string SanitizeSlug(string intentKey)
    {
        var sb = new StringBuilder(intentKey.Length);
        for (var i = 0; i < intentKey.Length; i++)
        {
            var ch = char.ToLowerInvariant(intentKey[i]);
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '-');
        }

        return sb.ToString().Trim('-');
    }
}
