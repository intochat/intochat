using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain.Graph;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

/// <summary>
/// Declarative <see cref="IGenerativeNode"/> engine (<c>doc2 §4</c>):
/// evaluates synthesized 0-tool factual recalls, 1-tool parametric skills, and N-step output-to-input dataflow workflows
/// directly in memory (&lt; 0.05 ms, zero Roslyn HTTP IPC, 100% Native AOT compatible) whenever <see cref="RuleExpression.ContextBindings"/>
/// carries declarative slot/step descriptors. Custom user/Teacher C# rules seamlessly delegate to <c>IntoChat.OS.Sandbox</c>.
/// </summary>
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

        // Instant -1.0f KnotInhibition preference switching: an inhibited rule abstains immediately in 1 turn.
        if (IsInhibited(rule.RuleId, activeFrontier, arena))
        {
            return new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], ElapsedMicros(sw), 0, []);
        }

        // Scope/length guardrail: complex multi-paragraph engineering specifications, numbered multi-step plans,
        // or fenced code blocks must ALWAYS escalate to System-2 reasoning instead of matching a 1-step/2-step reflex!
        if (IsComplexMultiGoalSpecification(utterance))
        {
            return new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], ElapsedMicros(sw), 0, []);
        }

        if (bindings.TryGetValue("anchors", out var anchorCsv) && !string.IsNullOrWhiteSpace(anchorCsv))
        {
            var anchors = anchorCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (anchors.Length > 0)
            {
                var hasSlots = int.TryParse(bindings.GetValueOrDefault("__slot_count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sc) && sc > 0;
                var matchedAnchors = anchors.Count(a => utterance.Contains(a, StringComparison.OrdinalIgnoreCase));
                // Slotless 0-arg rules require >=2 anchor hits when >=4 anchors exist to prevent 1-word false triggers;
                // parametric slot rules are already strictly constrained by their induced slot regex!
                var minRequired = (!hasSlots && anchors.Length >= 4) ? 2 : 1;
                if (matchedAnchors < minRequired)
                {
                    return new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], ElapsedMicros(sw), 0, []);
                }
            }
        }

        if (bindings.TryGetValue("__synthesized_step_count", out var rawStepCount)
            && int.TryParse(rawStepCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stepCount)
            && stepCount >= 2)
        {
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

        if (bindings.TryGetValue("__synthesized_tool", out var toolName))
        {
            var argsTemplate = bindings.GetValueOrDefault("__synthesized_args_template", "{}");
            var replyTemplate = bindings.GetValueOrDefault("__synthesized_reply_template", "Completed.");
            if (!TryBindSingleToolSlots(utterance, bindings, argsTemplate, replyTemplate, out var boundArgs, out var boundReply))
            {
                return new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], ElapsedMicros(sw), 0, []);
            }

            var calls = string.IsNullOrWhiteSpace(toolName)
                ? Array.Empty<PlannedRuleCapabilityWire>()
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

        return new EvaluateRuleWireResponse(true, Abstained: false, sha, $"\"{sha}\"", sha, [], ElapsedMicros(sw), 0, []);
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
            if (!TryExtractSlotValue(utterance, bindings, s, out var val))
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
            if (!TryExtractSlotValue(utterance, bindings, s, out var val))
            {
                return false;
            }

            slotValues[s] = val;
            boundReply = boundReply.Replace($"{{SLOT_{s}}}", val, StringComparison.Ordinal);
        }

        var steps = new PlannedRuleCapabilityWire[stepCount];
        for (var step = 0; step < stepCount; step++)
        {
            var tool = bindings.GetValueOrDefault($"__step_{step}_tool", string.Empty);
            if (string.IsNullOrWhiteSpace(tool))
            {
                return false;
            }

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

    private static bool IsInhibited(
        string ruleId,
        IReadOnlyDictionary<string, float>? activeFrontier,
        ResonanceArena? arena)
    {
        if (activeFrontier is not null)
        {
            if (activeFrontier.TryGetValue(ruleId, out var selfAct) && selfAct <= -0.15f)
            {
                return true;
            }

            if (activeFrontier.TryGetValue($"inhibit:{ruleId}", out var inhAct) && inhAct <= -0.15f)
            {
                return true;
            }

            if (arena is not null)
            {
                var pairs = activeFrontier.Select(static kv => (kv.Key, kv.Value)).ToArray();
                if (arena.ComputeNetInhibition(ruleId, pairs) <= -0.15f)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryExtractSlotValue(
        string utterance,
        IReadOnlyDictionary<string, string> bindings,
        int slotIndex,
        out string extracted)
    {
        // 1. Deterministic structural delimiter extraction (prefix/suffix token boundaries without regex crutches)
        if (bindings.TryGetValue($"__slot_{slotIndex}_prefixes", out var prefixCsv) && !string.IsNullOrWhiteSpace(prefixCsv))
        {
            foreach (var prefix in prefixCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (TryExtractTokenAfterPrefix(utterance, prefix, out extracted))
                {
                    return true;
                }
            }
        }

        if (bindings.TryGetValue($"__slot_{slotIndex}_suffixes", out var suffixCsv) && !string.IsNullOrWhiteSpace(suffixCsv))
        {
            foreach (var suffix in suffixCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (TryExtractTokenBeforeSuffix(utterance, suffix, out extracted))
                {
                    return true;
                }
            }
        }

        // 2. Legacy explicit regex override if supplied (never synthetic $a crutch)
        if (bindings.TryGetValue($"__slot_{slotIndex}_regex", out var pattern)
            && !string.IsNullOrWhiteSpace(pattern)
            && !string.Equals(pattern, "$a", StringComparison.Ordinal))
        {
            var m = Regex.Match(utterance, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (m.Success && m.Groups["val"].Success)
            {
                var candidate = m.Groups["val"].Value.Trim(' ', '.', ',', '!', '?', '"', '\'');
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    extracted = candidate;
                    return true;
                }
            }
        }

        // 3. Known slot candidate fallback
        if (bindings.TryGetValue($"__slot_{slotIndex}_candidates", out var candCsv) && !string.IsNullOrWhiteSpace(candCsv))
        {
            foreach (var candidate in candCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var idx = utterance.IndexOf(candidate, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    extracted = utterance.Substring(idx, candidate.Length);
                    return true;
                }
            }
        }

        extracted = string.Empty;
        return false;
    }

    private static bool TryExtractTokenAfterPrefix(string utterance, string prefix, out string extracted)
    {
        var searchStart = 0;
        while (searchStart < utterance.Length)
        {
            var idx = utterance.IndexOf(prefix, searchStart, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                break;
            }

            var atWordBoundary = idx == 0 || !char.IsLetterOrDigit(utterance[idx - 1]);
            var afterPrefix = idx + prefix.Length;
            var endsWordBoundary = afterPrefix < utterance.Length && char.IsWhiteSpace(utterance[afterPrefix]);
            if (atWordBoundary && endsWordBoundary)
            {
                var pos = afterPrefix;
                while (pos < utterance.Length && (char.IsWhiteSpace(utterance[pos]) || utterance[pos] is '"' or '\''))
                {
                    pos++;
                }

                var start = pos;
                while (pos < utterance.Length && IsSlotValueChar(utterance[pos]))
                {
                    pos++;
                }

                if (pos > start)
                {
                    extracted = utterance[start..pos].TrimEnd('.', ',', '!', '?', '"', '\'');
                    if (!string.IsNullOrWhiteSpace(extracted))
                    {
                        return true;
                    }
                }
            }

            searchStart = idx + Math.Max(1, prefix.Length);
        }

        extracted = string.Empty;
        return false;
    }

    private static bool TryExtractTokenBeforeSuffix(string utterance, string suffix, out string extracted)
    {
        var searchStart = 0;
        while (searchStart < utterance.Length)
        {
            var idx = utterance.IndexOf(suffix, searchStart, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                break;
            }

            var afterSuffix = idx + suffix.Length;
            var endsWordBoundary = afterSuffix >= utterance.Length || !char.IsLetterOrDigit(utterance[afterSuffix]);
            if (idx > 0 && char.IsWhiteSpace(utterance[idx - 1]) && endsWordBoundary)
            {
                var end = idx;
                while (end > 0 && (char.IsWhiteSpace(utterance[end - 1]) || utterance[end - 1] is '"' or '\''))
                {
                    end--;
                }

                var start = end;
                while (start > 0 && IsSlotValueChar(utterance[start - 1]))
                {
                    start--;
                }

                if (end > start)
                {
                    extracted = utterance[start..end].Trim('.', ',', '!', '?', '"', '\'');
                    if (!string.IsNullOrWhiteSpace(extracted))
                    {
                        return true;
                    }
                }
            }

            searchStart = idx + Math.Max(1, suffix.Length);
        }

        extracted = string.Empty;
        return false;
    }

    private static bool IsSlotValueChar(char ch)
        => char.IsLetterOrDigit(ch) || ch is '_' or '.' or '/' or ':' or '@' or '-';

    private static string EscapeJsonString(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static long ElapsedMicros(Stopwatch sw)
        => Math.Max(1L, (long)(sw.Elapsed.TotalMilliseconds * 1000.0));

    private static bool IsComplexMultiGoalSpecification(string utterance)
    {
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return false;
        }

        if (utterance.Length > 340)
        {
            return true;
        }

        var newlineCount = 0;
        foreach (var ch in utterance)
        {
            if (ch == '\n' && ++newlineCount >= 3)
            {
                return true;
            }
        }

        return utterance.Contains("```", StringComparison.Ordinal)
            || (utterance.Contains("1.", StringComparison.Ordinal) && utterance.Contains("2.", StringComparison.Ordinal) && utterance.Contains("3.", StringComparison.Ordinal));
    }
}

/// <summary>
/// Concrete <see cref="IGenerativeKnot"/> wrapping a declarative <see cref="RuleExpression"/> (<c>doc2 §4</c>).
/// </summary>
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
        foreach (var (k, v) in descriptor.ContextBindings)
        {
            merged[k] = v;
        }

        var outcome = GenerativeSkillPlanMatcher.EvaluateDeclarative(descriptor, merged, context.Utterance, context.ActiveFrontier);
        if (!outcome.Succeeded || outcome.Abstained)
        {
            return ValueTask.FromResult(GenerativeKnotResult.Abstain());
        }

        var calls = outcome.PlannedCalls
            .Select(static c => new GenerativeToolCall(c.ToolOrContractName, c.ArgumentsJson))
            .ToArray();
        return ValueTask.FromResult(calls.Length == 0
            ? GenerativeKnotResult.Reply(outcome.ResponseText ?? string.Empty)
            : GenerativeKnotResult.Execute(calls, outcome.ResponseText));
    }
}
