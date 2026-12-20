using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Graph;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static class GenerativeSkillPlanMatcher
{
    public static bool HasDeclarativePlan(RuleExpression rule)
        => rule.ContextBindings is not null
           && (rule.ContextBindings.ContainsKey("__synthesized_tool")
               || rule.ContextBindings.ContainsKey("__synthesized_step_count"));

    public static EvaluateRuleWireResponse EvaluateDeclarative(
        RuleExpression rule,
        IReadOnlyDictionary<string, string> bindings,
        string utterance,
        IReadOnlyDictionary<string, float>? activeFrontier = null,
        ResonanceArena? arena = null)
    {
        var sw = Stopwatch.StartNew();
        var sha = ComputeSourceSha256(rule.CSharpExpressionSource);

        if (IsInhibited(rule.RuleId, activeFrontier, arena)
            || IsComplexMultiGoalSpecification(utterance)
            || !PassesAnchorGate(bindings, utterance))
        {
            return new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], ElapsedMicros(sw), 0, []);
        }

        if (TryEvaluateMultiStep(bindings, utterance, sha, sw) is { } multiResult)
        {
            return multiResult;
        }

        if (TryEvaluateSingleTool(bindings, utterance, sha, sw) is { } singleResult)
        {
            return singleResult;
        }

        return new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], ElapsedMicros(sw), 0, []);
    }

    public static bool TryBindSingleToolSlots(
        string utterance,
        IReadOnlyDictionary<string, string> bindings,
        string argsTemplate,
        string replyTemplate,
        out string boundArgs,
        out string boundReply)
    {
        boundArgs = argsTemplate;
        boundReply = replyTemplate;
        var slotCount = int.TryParse(bindings.GetValueOrDefault("__slot_count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sc) ? sc : 0;
        for (var s = 0; s < slotCount; s++)
        {
            if (!GenerativeSlotExtractor.TryExtractSlotValue(utterance, bindings, s, out var val))
            {
                return false;
            }

            boundArgs = boundArgs.Replace($"{{SLOT_{s}}}", EscapeJsonString(val), StringComparison.Ordinal);
            boundReply = boundReply.Replace($"{{SLOT_{s}}}", val, StringComparison.Ordinal);
        }

        return true;
    }

    public static bool TryBindMultiStepTemplates(
        string utterance,
        IReadOnlyDictionary<string, string> bindings,
        int stepCount,
        string replyTemplate,
        out PlannedRuleCapabilityWire[] planned,
        out string boundReply)
    {
        planned = [];
        boundReply = replyTemplate;
        var slotCount = int.TryParse(bindings.GetValueOrDefault("__slot_count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sc) ? sc : 0;
        var slotValues = new string[slotCount];
        for (var s = 0; s < slotCount; s++)
        {
            if (!GenerativeSlotExtractor.TryExtractSlotValue(utterance, bindings, s, out var val)) { return false; }
            slotValues[s] = val;
            boundReply = boundReply.Replace($"{{SLOT_{s}}}", val, StringComparison.Ordinal);
        }

        var steps = new PlannedRuleCapabilityWire[stepCount];
        for (var step = 0; step < stepCount; step++)
        {
            var tool = bindings.GetValueOrDefault($"__step_{step}_tool", string.Empty);
            if (string.IsNullOrWhiteSpace(tool)) { return false; }
            var args = bindings.GetValueOrDefault($"__step_{step}_args", "{}");
            for (var sIdx = 0; sIdx < slotValues.Length; sIdx++)
            {
                args = args.Replace($"{{SLOT_{sIdx}}}", EscapeJsonString(slotValues[sIdx]), StringComparison.Ordinal);
            }

            steps[step] = new PlannedRuleCapabilityWire(tool, args);
        }

        planned = steps;
        return true;
    }

    public static string ComputeSourceSha256(string source)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));

    private static EvaluateRuleWireResponse? TryEvaluateMultiStep(
        IReadOnlyDictionary<string, string> bindings,
        string utterance,
        string sha,
        Stopwatch sw)
    {
        if (!bindings.TryGetValue("__synthesized_step_count", out var rawStepCount)
            || !int.TryParse(rawStepCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stepCount)
            || stepCount < 2)
        {
            return null;
        }

        var replyTemplate = bindings.GetValueOrDefault("__synthesized_reply_template", "Completed workflow.");
        if (!TryBindMultiStepTemplates(utterance, bindings, stepCount, replyTemplate, out var plannedSteps, out var boundMultiReply))
        {
            return new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], ElapsedMicros(sw), 0, []);
        }

        return new EvaluateRuleWireResponse(
            true,
            Abstained: false,
            sha,
            JsonSerializer.Serialize(boundMultiReply, ResonanceCheckpointJsonContext.Default.String),
            boundMultiReply,
            plannedSteps,
            ElapsedMicros(sw),
            0,
            []);
    }

    private static EvaluateRuleWireResponse? TryEvaluateSingleTool(
        IReadOnlyDictionary<string, string> bindings,
        string utterance,
        string sha,
        Stopwatch sw)
    {
        if (!bindings.TryGetValue("__synthesized_tool", out var toolName))
        {
            return null;
        }

        var argsTemplate = bindings.GetValueOrDefault("__synthesized_args_template", "{}");
        var replyTemplate = bindings.GetValueOrDefault("__synthesized_reply_template", "Completed.");
        if (!TryBindSingleToolSlots(utterance, bindings, argsTemplate, replyTemplate, out var boundArgs, out var boundReply))
        {
            return new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], ElapsedMicros(sw), 0, []);
        }

        PlannedRuleCapabilityWire[] calls = string.IsNullOrWhiteSpace(toolName)
            ? []
            : [new PlannedRuleCapabilityWire(toolName, boundArgs)];
        return new EvaluateRuleWireResponse(
            true,
            Abstained: false,
            sha,
            JsonSerializer.Serialize(boundReply, ResonanceCheckpointJsonContext.Default.String),
            boundReply,
            calls,
            ElapsedMicros(sw),
            0,
            []);
    }

    private static bool PassesAnchorGate(IReadOnlyDictionary<string, string> bindings, string utterance)
    {
        if (!bindings.TryGetValue("anchors", out var anchorCsv) || string.IsNullOrWhiteSpace(anchorCsv))
        {
            return true;
        }

        var anchors = anchorCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (anchors.Length == 0) { return true; }
        var hasSlots = int.TryParse(bindings.GetValueOrDefault("__slot_count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sc) && sc > 0;
        var matchedAnchors = anchors.Count(a => utterance.Contains(a, StringComparison.OrdinalIgnoreCase));
        var minRequired = int.TryParse(bindings.GetValueOrDefault("__min_anchors"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ma) && ma > 0
            ? Math.Min(anchors.Length, ma) : (!hasSlots && anchors.Length >= 4) ? 2 : 1;
        return matchedAnchors >= minRequired;
    }

    private static bool IsInhibited(string ruleId, IReadOnlyDictionary<string, float>? activeFrontier, ResonanceArena? arena)
    {
        if (activeFrontier is null) { return false; }
        if (activeFrontier.TryGetValue(ruleId, out var selfAct) && selfAct <= -0.15f) { return true; }
        if (activeFrontier.TryGetValue($"inhibit:{ruleId}", out var inhAct) && inhAct <= -0.15f) { return true; }
        if (arena is null) { return false; }
        var pairs = activeFrontier.Select(static kv => (kv.Key, kv.Value)).ToArray();
        return arena.ComputeNetInhibition(ruleId, pairs) <= -0.15f;
    }

    private static string EscapeJsonString(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static long ElapsedMicros(Stopwatch sw) => Math.Max(1L, (long)(sw.Elapsed.TotalMilliseconds * 1000.0));

    private static bool IsComplexMultiGoalSpecification(string utterance)
    {
        if (string.IsNullOrWhiteSpace(utterance)) { return false; }
        if (utterance.Length > 340) { return true; }
        var newlines = utterance.Count(static ch => ch == '\n');
        return newlines >= 3
            || utterance.Contains("```", StringComparison.Ordinal)
            || (utterance.Contains("1.", StringComparison.Ordinal) && utterance.Contains("2.", StringComparison.Ordinal) && utterance.Contains("3.", StringComparison.Ordinal));
    }
}

public sealed class DeclarativeGenerativeNode(RuleExpression descriptor) : IGenerativeKnot
{
    public string Id => descriptor.RuleId;
    public KnotModality Modality => descriptor.HierarchyLevel >= 2 ? KnotModality.StablePattern : KnotModality.ToolBinding;
    public int Level => descriptor.HierarchyLevel;
    public float Activation => 1.0f;
    public float VerificationScore => descriptor.VerificationScore;
    public RuleExpression Descriptor => descriptor;

    public ValueTask<GenerativeKnotResult> EvaluateAsync(ResonanceEvaluationContext context, CancellationToken ct = default)
    {
        var merged = new Dictionary<string, string>(context.Bindings, StringComparer.Ordinal);
        foreach (var (k, v) in descriptor.ContextBindings) { merged[k] = v; }
        var outcome = GenerativeSkillPlanMatcher.EvaluateDeclarative(descriptor, merged, context.Utterance, context.ActiveFrontier);
        if (!outcome.Succeeded || outcome.Abstained) { return ValueTask.FromResult(GenerativeKnotResult.Abstain()); }
        var calls = outcome.PlannedCalls.Select(static c => new GenerativeToolCall(c.ToolOrContractName, c.ArgumentsJson)).ToArray();
        return ValueTask.FromResult(calls.Length == 0
            ? GenerativeKnotResult.Reply(outcome.ResponseText ?? string.Empty)
            : GenerativeKnotResult.Execute(calls, outcome.ResponseText));
    }
}
