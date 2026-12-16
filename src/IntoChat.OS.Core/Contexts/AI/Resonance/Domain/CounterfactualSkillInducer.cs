using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

/// <summary>
/// Pure DDD Domain Service for Episode Clustering, Declarative Slot/Dataflow Induction, and
/// Counterfactual Positive + 32-Foil Verification (<c>doc2 §2.3 &amp; §4</c>).
/// </summary>
internal static class CounterfactualSkillInducer
{

    public static List<List<CognitiveEpisodeTrace>> GroupIntoCandidateClusters(
        IReadOnlyList<CognitiveEpisodeTrace> episodes,
        int minClusterSize)
    {
        var clusters = new List<List<CognitiveEpisodeTrace>>();

        var toolEps = episodes.Where(static e => e.ToolCalls.Count > 0).ToArray();
        foreach (var grp in toolEps.GroupBy(BuildToolSchemaSignature, StringComparer.Ordinal))
        {
            var list = grp.ToList();
            if (list.Count >= minClusterSize)
            {
                clusters.Add(list);
            }
        }

        var factEps = episodes.Where(static e => e.ToolCalls.Count == 0 && !string.IsNullOrWhiteSpace(e.ReplyText)).ToList();
        var assigned = new bool[factEps.Count];
        for (var i = 0; i < factEps.Count; i++)
        {
            if (assigned[i]) { continue; }
            var bucket = new List<CognitiveEpisodeTrace> { factEps[i] };
            assigned[i] = true;
            for (var j = i + 1; j < factEps.Count; j++)
            {
                if (assigned[j]) { continue; }
                var sim = ResonanceArena.CosineSimilarity(factEps[i].CanonicalEmbedding, factEps[j].CanonicalEmbedding);
                if (sim >= 0.70f || string.Equals(factEps[i].ReplyText, factEps[j].ReplyText, StringComparison.OrdinalIgnoreCase))
                {
                    bucket.Add(factEps[j]);
                    assigned[j] = true;
                }
            }

            if (bucket.Count >= minClusterSize)
            {
                clusters.Add(bucket);
            }
        }

        return clusters;
    }

    public static string ComputeClusterSignature(IReadOnlyList<CognitiveEpisodeTrace> cluster)
    {
        var key = cluster[0].ToolCalls.Count > 0
            ? BuildToolSchemaSignature(cluster[0])
            : cluster[0].ReplyText;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexStringLower(hash[..6]);
    }

    private static readonly (string KnotId, string Utterance)[] Canonical32FoilCorpus =
    [
        ("knot:foil-weather", "What is the weather forecast in Tokyo tomorrow?"),
        ("knot:foil-standup", "What time is our daily standup meeting?"),
        ("knot:foil-pasta", "How long should I boil salted pasta water?"),
        ("knot:foil-invoice", "Export Q4 customer invoice PDF totals."),
        ("knot:foil-flight", "Check airline boarding gate and seat assignment."),
        ("knot:foil-music", "Play calm ambient piano focus playlist."),
        ("knot:foil-calendar", "Reschedule Friday afternoon dentist appointment."),
        ("knot:foil-tax", "Calculate quarterly VAT withholding rate."),
        ("knot:foil-recipe", "List ingredients for sourdough starter feeding."),
        ("knot:foil-translate", "Translate welcome greeting into Japanese."),
        ("knot:foil-stock", "Read closing price for semiconductor index."),
        ("knot:foil-dns", "Flush local DNS resolver cache entries."),
        ("knot:foil-usb", "Format external backup drive as exFAT."),
        ("knot:foil-ssh", "Generate an ed25519 SSH key pair."),
        ("knot:foil-photo", "Crop portrait image to 16:9 aspect ratio."),
        ("knot:foil-audio", "Convert recorded voice memo to mono WAV."),
        ("knot:foil-slack", "Mute notifications in general channel for two hours."),
        ("knot:foil-email", "Draft polite thank-you note to conference host."),
        ("knot:foil-chess", "Analyze Sicilian Defense knight fork tactic."),
        ("knot:foil-quantum", "Explain lattice gauge theory renormalization."),
        ("knot:foil-garden", "When should heirloom tomatoes be pruned?"),
        ("knot:foil-sleep", "Set bedtime alarm for 06:30 local time."),
        ("knot:foil-map", "Find shortest cycling route across the bridge."),
        ("knot:foil-battery", "Show laptop battery cycle count and wear level."),
        ("knot:foil-font", "Compare serif typography kerning tables."),
        ("knot:foil-pdf", "Merge three scanned PDF receipts into one file."),
        ("knot:foil-ledger", "Reconcile petty cash expense ledger."),
        ("knot:foil-telemetry", "Plot CPU thermal throttling histogram."),
        ("knot:foil-podcast", "Summarize yesterday morning podcast transcript."),
        ("knot:foil-shader", "Write GLSL fragment shader for radial blur."),
        ("knot:foil-physics", "Compute orbital transfer delta-v budget."),
        ("knot:foil-library", "Renew overdue library book reservation."),
    ];

    public static ResonanceArena Build32FoilArena(ResonanceArena? sourceArena = null)
    {
        var foilArena = sourceArena ?? new ResonanceArena();
        foreach (var (knotId, utterance) in Canonical32FoilCorpus)
        {
            _ = foilArena.EnsureKnot(knotId, KnotKind.Sensory, hierarchyLevel: 0, modality: "foil", anchor: utterance);
        }

        return foilArena;
    }

    public static async ValueTask<(bool Passed, string CompiledSha256, float Score)> VerifyCandidateCounterfactuallyAsync(
        SandboxedRuleExpressionEvaluator evaluator,
        RuleExpression candidate,
        IReadOnlyList<CognitiveEpisodeTrace> foils,
        IReadOnlyList<CognitiveEpisodeTrace> positiveCluster,
        bool requirePositiveMatches,
        CancellationToken ct,
        ResonanceArena? arena = null)
    {
        var (valid, sha, _) = await evaluator.ValidateAndCompileAsync(candidate, ct).ConfigureAwait(false);
        if (!valid || string.IsNullOrEmpty(sha))
        {
            return (false, string.Empty, 0f);
        }

        if (requirePositiveMatches)
        {
            if (positiveCluster.Count == 0)
            {
                return (false, sha, 0f);
            }

            foreach (var ep in positiveCluster)
            {
                var frontier = ep.ActiveKnotIds.ToDictionary(static id => id, static _ => 0.85f, StringComparer.Ordinal);
                var res = await evaluator.EvaluateRuleInJailAsync(candidate, ep.Utterance, frontier, timeoutMs: 50, ct: ct).ConfigureAwait(false);
                if (!res.Succeeded || res.Abstained || ep.ToolCalls.Count != res.PlannedCalls.Length)
                {
                    return (false, sha, 0f);
                }

                var simulatedOutputs = new List<Dictionary<string, string>>(ep.ToolCalls.Count);
                for (var i = 0; i < ep.ToolCalls.Count; i++)
                {
                    var resolvedPlannedArgs = ResolveStepDataflowPlaceholders(res.PlannedCalls[i].ArgumentsJson, simulatedOutputs, escapeForJson: true);
                    if (!string.Equals(ep.ToolCalls[i].ToolName, res.PlannedCalls[i].ToolOrContractName, StringComparison.Ordinal)
                        || !JsonStructurallyEqual(ep.ToolCalls[i].ArgumentsJson, resolvedPlannedArgs))
                    {
                        return (false, sha, 0f);
                    }

                    simulatedOutputs.Add(ExtractFlatJsonResultFields(ep.ToolCalls[i].ResultJson));
                }
            }
        }

        var checkedFoils = 0;
        foreach (var foil in foils.Take(32))
        {
            var frontier = foil.ActiveKnotIds.ToDictionary(static id => id, static _ => 0.85f, StringComparer.Ordinal);
            var res = await evaluator.EvaluateRuleInJailAsync(candidate, foil.Utterance, frontier, timeoutMs: 50, ct: ct).ConfigureAwait(false);
            if (!res.Succeeded || !res.Abstained)
            {
                return (false, sha, 0f);
            }

            checkedFoils++;
        }

        var effectiveArena = arena ?? Build32FoilArena();
        var positiveKnots = positiveCluster.SelectMany(static p => p.ActiveKnotIds).ToHashSet(StringComparer.Ordinal);
        var positiveUtterances = positiveCluster.Select(static p => p.Utterance).ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < effectiveArena.NodeCount && checkedFoils < 32; i++)
        {
            var slot = effectiveArena.GetKnotSlotAt(i);
            if (positiveKnots.Contains(slot.Id) || slot.Kind == KnotKind.Rule)
            {
                continue;
            }

            var foilText = slot.Anchor ?? slot.Id;
            if (positiveUtterances.Contains(foilText))
            {
                continue;
            }

            var frontier = new Dictionary<string, float>(StringComparer.Ordinal) { [slot.Id] = 0.85f };
            var netInhibition = effectiveArena.ComputeNetInhibition(candidate.RuleId, [(slot.Id, 0.85f)]);
            if (netInhibition <= -0.15f)
            {
                checkedFoils++;
                continue;
            }

            var res = await evaluator.EvaluateRuleInJailAsync(
                candidate,
                foilText,
                frontier,
                timeoutMs: 50,
                ct: ct).ConfigureAwait(false);
            if (!res.Succeeded || !res.Abstained)
            {
                return (false, sha, 0f);
            }

            checkedFoils++;
        }

        // Guarantee full 32-foil arena knot verification even when caller's arena had fewer than 32 non-rule knots
        if (checkedFoils < 32)
        {
            foreach (var (knotId, utterance) in Canonical32FoilCorpus)
            {
                if (checkedFoils >= 32)
                {
                    break;
                }

                if (positiveKnots.Contains(knotId) || positiveUtterances.Contains(utterance))
                {
                    continue;
                }

                var res = await evaluator.EvaluateRuleInJailAsync(
                    candidate,
                    utterance,
                    new Dictionary<string, float>(StringComparer.Ordinal) { [knotId] = 0.85f },
                    timeoutMs: 50,
                    ct: ct).ConfigureAwait(false);
                if (!res.Succeeded || !res.Abstained)
                {
                    return (false, sha, 0f);
                }

                checkedFoils++;
            }
        }

        var emptyRes = await evaluator.EvaluateRuleInJailAsync(candidate, string.Empty, new Dictionary<string, float>(), timeoutMs: 50, ct: ct).ConfigureAwait(false);
        if (!emptyRes.Abstained)
        {
            return (false, sha, 0f);
        }

        return (true, sha, 1.0f);
    }

    public static RuleExpression? SynthesizeRule(
        IReadOnlyList<CognitiveEpisodeTrace> cluster,
        string clusterSig,
        IReadOnlyList<CognitiveEpisodeTrace> foils)
    {
        if (cluster.Count == 0)
        {
            return null;
        }

        var first = cluster[0];
        var anchorWords = ExtractClusterIntentAnchors(cluster, foils);
        if (anchorWords.Length == 0)
        {
            return null;
        }

        var bindings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["anchors"] = string.Join('|', anchorWords),
        };

        if (first.ToolCalls.Count == 0)
        {
            return SynthesizeFactualRule(cluster, clusterSig, bindings);
        }

        if (first.ToolCalls.Count == 1)
        {
            return SynthesizeSingleToolRule(cluster, clusterSig, anchorWords, bindings);
        }

        if (first.ToolCalls.Count is >= 2 and <= 6 && cluster.All(c => c.ToolCalls.Count == first.ToolCalls.Count))
        {
            return SynthesizeMultiStepWorkflowRule(cluster, clusterSig, anchorWords, bindings);
        }

        return null;
    }

    public static Dictionary<string, string> ExtractFlatJsonResultFields(string? resultJson)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(resultJson))
        {
            return map;
        }

        try
        {
            using var doc = JsonDocument.Parse(resultJson);
            FlattenJsonElement(doc.RootElement, prefix: string.Empty, map, depth: 0);
        }
        catch (JsonException)
        {
        }

        return map;
    }

    public static string ResolveStepDataflowPlaceholders(
        string template,
        IReadOnlyList<Dictionary<string, string>> completedStepOutputs,
        bool escapeForJson)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains("{STEP_", StringComparison.Ordinal))
        {
            return template;
        }

        var resolved = template;
        for (var prev = 0; prev < completedStepOutputs.Count; prev++)
        {
            foreach (var (propName, val) in completedStepOutputs[prev])
            {
                var token = $"{{STEP_{prev}_$.{propName}}}";
                if (resolved.Contains(token, StringComparison.Ordinal))
                {
                    var repl = escapeForJson
                        ? val.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
                        : val;
                    resolved = resolved.Replace(token, repl, StringComparison.Ordinal);
                }
            }
        }

        return resolved;
    }

    private static RuleExpression? SynthesizeFactualRule(
        IReadOnlyList<CognitiveEpisodeTrace> cluster,
        string clusterSig,
        Dictionary<string, string> bindings)
    {
        var first = cluster[0];
        if (!cluster.All(c => string.Equals(c.ReplyText, first.ReplyText, StringComparison.Ordinal)))
        {
            return null;
        }

        bindings["reply"] = first.ReplyText;
        bindings["__synthesized_tool"] = string.Empty;
        bindings["__synthesized_args_template"] = "{}";
        bindings["__synthesized_reply_template"] = first.ReplyText;
        bindings["__slot_count"] = "0";

        const string csharpFact = """
            var anchors = ctx["anchors"].Split('|', StringSplitOptions.RemoveEmptyEntries);
            var minRequired = Math.Min(3, Math.Max(1, (anchors.Length + 1) / 2));
            if (anchors.Count(a => utterance.Contains(a, StringComparison.OrdinalIgnoreCase)) < minRequired) return Abstain("no_anchor");
            return Reply(ctx["reply"]);
            """;
        return new RuleExpression($"rule:fact:{clusterSig}", csharpFact, cluster.Count, bindings, Score: 0.94f, HierarchyLevel: 1);
    }

    private static RuleExpression? SynthesizeSingleToolRule(
        IReadOnlyList<CognitiveEpisodeTrace> cluster,
        string clusterSig,
        string[] anchorWords,
        Dictionary<string, string> bindings)
    {
        var first = cluster[0];
        var toolName = first.ToolCalls[0].ToolName;
        var parsedArgs = cluster.Select(c => ParseFlatJsonArgs(c.ToolCalls[0].ArgumentsJson)).ToArray();
        if (parsedArgs.Any(static p => p is null))
        {
            return null;
        }

        var keys = parsedArgs[0]!.Keys.OrderBy(static k => k, StringComparer.Ordinal).ToArray();
        var argsParts = new List<string>(keys.Length);
        var replyTemplate = BuildGroundedReplyTemplate(first.ReplyText, parsedArgs[0]!);
        var slotIdx = 0;

        foreach (var key in keys)
        {
            var distinctVals = parsedArgs.Select(p => p![key]).DistinctBy(static v => v.RawText, StringComparer.OrdinalIgnoreCase).ToArray();
            if (distinctVals.Length == 1 && !cluster.All(c => c.Utterance.Contains(distinctVals[0].RawText, StringComparison.OrdinalIgnoreCase)))
            {
                argsParts.Add($"\"{EscapeJsonKey(key)}\":{distinctVals[0].JsonLiteral}");
            }
            else
            {
                if (!cluster.Select((ep, idx) => (ep, val: parsedArgs[idx]![key].RawText))
                    .All(pair => !string.IsNullOrWhiteSpace(pair.val) && pair.ep.Utterance.Contains(pair.val, StringComparison.OrdinalIgnoreCase)))
                {
                    return null;
                }

                RecordSlotMetadata(bindings, slotIdx, cluster, [.. parsedArgs.Select(p => p![key].RawText)], distinctVals.Select(static v => v.RawText));

                var isNumericOrBool = parsedArgs[0]![key].IsRawLiteral;
                argsParts.Add(isNumericOrBool
                    ? $"\"{EscapeJsonKey(key)}\":{{SLOT_{slotIdx}}}"
                    : $"\"{EscapeJsonKey(key)}\":\"{{SLOT_{slotIdx}}}\"");

                var firstVal = parsedArgs[0]![key].RawText;
                if (!string.IsNullOrWhiteSpace(firstVal) && replyTemplate.Contains(firstVal, StringComparison.OrdinalIgnoreCase))
                {
                    replyTemplate = Regex.Replace(replyTemplate, Regex.Escape(firstVal), $"{{SLOT_{slotIdx}}}", RegexOptions.IgnoreCase);
                }

                slotIdx++;
            }
        }

        var argsTemplate = "{" + string.Join(',', argsParts) + "}";
        bindings["tool"] = toolName;
        bindings["args_tpl"] = argsTemplate;
        bindings["reply_tpl"] = replyTemplate;
        bindings["__synthesized_tool"] = toolName;
        bindings["__synthesized_args_template"] = argsTemplate;
        bindings["__synthesized_reply_template"] = replyTemplate;
        bindings["__slot_count"] = slotIdx.ToString(CultureInfo.InvariantCulture);

        var allSlotVals = keys.SelectMany(k => parsedArgs.Select(p => p![k].RawText)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var slotSubTokens = allSlotVals.SelectMany(ConceptTokenizer.ExtractStructuralTokens).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cleanAnchors = anchorWords.Where(a => !allSlotVals.Contains(a) && !slotSubTokens.Contains(a)).ToArray();
        if (cleanAnchors.Length > 0)
        {
            bindings["anchors"] = string.Join('|', cleanAnchors);
        }

        const string csharpTool = """
            if (!ctx["anchors"].Split('|').Any(a => utterance.Contains(a, StringComparison.OrdinalIgnoreCase))) return Abstain("no_anchor");
            return Call(ctx["tool"], ctx["args_tpl"], ctx["reply_tpl"]);
            """;

        return new RuleExpression(
            $"rule:tool:{toolName}:{clusterSig}",
            csharpTool,
            Seed: cluster.Count,
            ContextBindings: bindings,
            Score: 0.95f,
            HierarchyLevel: 1,
            AllowedCapabilities: [toolName]);
    }

    private static RuleExpression? SynthesizeMultiStepWorkflowRule(
        IReadOnlyList<CognitiveEpisodeTrace> cluster,
        string clusterSig,
        string[] anchorWords,
        Dictionary<string, string> bindings)
    {
        var stepCount = cluster[0].ToolCalls.Count;
        var parsedByEpisode = new Dictionary<string, (string RawText, string JsonLiteral, bool IsRawLiteral)>[cluster.Count][];
        var outputsByEpisode = new Dictionary<string, string>[cluster.Count][];

        for (var e = 0; e < cluster.Count; e++)
        {
            parsedByEpisode[e] = new Dictionary<string, (string RawText, string JsonLiteral, bool IsRawLiteral)>[stepCount];
            outputsByEpisode[e] = new Dictionary<string, string>[stepCount];
            for (var s = 0; s < stepCount; s++)
            {
                var parsed = ParseFlatJsonArgs(cluster[e].ToolCalls[s].ArgumentsJson);
                if (parsed is null)
                {
                    return null;
                }

                parsedByEpisode[e][s] = parsed;
                outputsByEpisode[e][s] = ExtractFlatJsonResultFields(cluster[e].ToolCalls[s].ResultJson);
            }
        }

        var slotIdx = 0;
        var allSlotWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var replyTemplate = string.IsNullOrWhiteSpace(cluster[0].ReplyText)
            ? $"Executed {stepCount}-step workflow."
            : cluster[0].ReplyText;
        var allowedTools = new List<string>(stepCount);

        for (var s = 0; s < stepCount; s++)
        {
            var toolName = cluster[0].ToolCalls[s].ToolName;
            if (!cluster.All(c => string.Equals(c.ToolCalls[s].ToolName, toolName, StringComparison.Ordinal)))
            {
                return null;
            }

            allowedTools.Add(toolName);
            var keys = parsedByEpisode[0][s].Keys.OrderBy(static k => k, StringComparer.Ordinal).ToArray();
            var stepParts = new List<string>(keys.Length);

            foreach (var key in keys)
            {
                var distinctVals = Enumerable.Range(0, cluster.Count)
                    .Select(e => parsedByEpisode[e][s][key])
                    .DistinctBy(static v => v.RawText, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                var matchedUpstreamPlaceholder = TryFindUpstreamDataflowPlaceholder(cluster, parsedByEpisode, outputsByEpisode, s, key);
                if (matchedUpstreamPlaceholder is not null)
                {
                    var isRaw = parsedByEpisode[0][s][key].IsRawLiteral;
                    stepParts.Add(isRaw
                        ? $"\"{EscapeJsonKey(key)}\":{matchedUpstreamPlaceholder}"
                        : $"\"{EscapeJsonKey(key)}\":\"{matchedUpstreamPlaceholder}\"");
                    var sampleUpstream = parsedByEpisode[0][s][key].RawText;
                    if (!string.IsNullOrWhiteSpace(sampleUpstream) && replyTemplate.Contains(sampleUpstream, StringComparison.OrdinalIgnoreCase))
                    {
                        replyTemplate = Regex.Replace(replyTemplate, Regex.Escape(sampleUpstream), matchedUpstreamPlaceholder, RegexOptions.IgnoreCase);
                    }

                    continue;
                }

                if (distinctVals.Length == 1 && !cluster.All(c => c.Utterance.Contains(distinctVals[0].RawText, StringComparison.OrdinalIgnoreCase)))
                {
                    stepParts.Add($"\"{EscapeJsonKey(key)}\":{distinctVals[0].JsonLiteral}");
                    continue;
                }

                var perEpisodeVals = Enumerable.Range(0, cluster.Count).Select(e => parsedByEpisode[e][s][key].RawText).ToArray();
                if (!cluster.Select((ep, idx) => (ep, val: perEpisodeVals[idx]))
                    .All(pair => !string.IsNullOrWhiteSpace(pair.val) && pair.ep.Utterance.Contains(pair.val, StringComparison.OrdinalIgnoreCase)))
                {
                    return null;
                }

                foreach (var v in perEpisodeVals) { allSlotWords.Add(v); }

                var existingSlot = FindExistingSlot(bindings, slotIdx, perEpisodeVals);
                int activeSlot;
                if (existingSlot >= 0)
                {
                    activeSlot = existingSlot;
                }
                else
                {
                    activeSlot = slotIdx++;
                    RecordSlotMetadata(bindings, activeSlot, cluster, perEpisodeVals, distinctVals.Select(static v => v.RawText));
                    bindings[$"__slot_{activeSlot}_ep_vals"] = string.Join('\u001F', perEpisodeVals);
                }

                var isNumericOrBool = parsedByEpisode[0][s][key].IsRawLiteral;
                stepParts.Add(isNumericOrBool
                    ? $"\"{EscapeJsonKey(key)}\":{{SLOT_{activeSlot}}}"
                    : $"\"{EscapeJsonKey(key)}\":\"{{SLOT_{activeSlot}}}\"");

                var firstVal = perEpisodeVals[0];
                if (!string.IsNullOrWhiteSpace(firstVal) && replyTemplate.Contains(firstVal, StringComparison.OrdinalIgnoreCase))
                {
                    replyTemplate = Regex.Replace(replyTemplate, Regex.Escape(firstVal), $"{{SLOT_{activeSlot}}}", RegexOptions.IgnoreCase);
                }
            }

            bindings[$"__step_{s}_tool"] = toolName;
            bindings[$"__step_{s}_args"] = "{" + string.Join(',', stepParts) + "}";
        }

        for (var prev = stepCount - 1; prev >= 0; prev--)
        {
            foreach (var (propName, sampleVal) in outputsByEpisode[0][prev])
            {
                if (sampleVal.Length >= 3
                    && !allSlotWords.Contains(sampleVal)
                    && replyTemplate.Contains(sampleVal, StringComparison.OrdinalIgnoreCase)
                    && cluster.All(static ep => ep.ReplyText.Length > 0))
                {
                    replyTemplate = Regex.Replace(replyTemplate, Regex.Escape(sampleVal), $"{{STEP_{prev}_$.{propName}}}", RegexOptions.IgnoreCase);
                }
            }
        }

        var slotSubTokens = allSlotWords.SelectMany(ConceptTokenizer.ExtractStructuralTokens).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cleanAnchors = anchorWords.Where(a => !allSlotWords.Contains(a) && !slotSubTokens.Contains(a)).ToArray();
        if (cleanAnchors.Length > 0)
        {
            bindings["anchors"] = string.Join('|', cleanAnchors);
        }

        bindings["__synthesized_step_count"] = stepCount.ToString(CultureInfo.InvariantCulture);
        bindings["__synthesized_reply_template"] = replyTemplate;
        bindings["__slot_count"] = slotIdx.ToString(CultureInfo.InvariantCulture);

        const string csharpChain = """
            if (!ctx["anchors"].Split('|').Any(a => utterance.Contains(a, StringComparison.OrdinalIgnoreCase))) return Abstain("no_anchor");
            var n = int.Parse(ctx["__synthesized_step_count"], CultureInfo.InvariantCulture);
            var calls = Enumerable.Range(0, n).Select(s => (ctx[$"__step_{s}_tool"], ctx[$"__step_{s}_args"])).ToArray();
            return CallMany(calls, ctx["__synthesized_reply_template"]);
            """;

        return new RuleExpression(
            $"rule:chain:{stepCount}steps:{clusterSig}",
            csharpChain,
            Seed: cluster.Count,
            ContextBindings: bindings,
            Score: 0.96f,
            HierarchyLevel: 2,
            AllowedCapabilities: [.. allowedTools.Distinct(StringComparer.Ordinal)]);
    }

    private static string? TryFindUpstreamDataflowPlaceholder(
        IReadOnlyList<CognitiveEpisodeTrace> cluster,
        Dictionary<string, (string RawText, string JsonLiteral, bool IsRawLiteral)>[][] parsedByEpisode,
        Dictionary<string, string>[][] outputsByEpisode,
        int currentStep,
        string key)
    {
        if (currentStep <= 0)
        {
            return null;
        }

        for (var prev = currentStep - 1; prev >= 0; prev--)
        {
            foreach (var propName in outputsByEpisode[0][prev].Keys)
            {
                var matchesAll = true;
                for (var e = 0; e < cluster.Count; e++)
                {
                    var argRaw = parsedByEpisode[e][currentStep][key].RawText;
                    if (string.IsNullOrWhiteSpace(argRaw)
                        || !outputsByEpisode[e][prev].TryGetValue(propName, out var outVal)
                        || !string.Equals(argRaw, outVal, StringComparison.OrdinalIgnoreCase))
                    {
                        matchesAll = false;
                        break;
                    }
                }

                if (matchesAll && !cluster.All(ep => ep.Utterance.Contains(outputsByEpisode[0][prev][propName], StringComparison.OrdinalIgnoreCase)))
                {
                    return $"{{STEP_{prev}_$.{propName}}}";
                }
            }
        }

        return null;
    }

    private static int FindExistingSlot(Dictionary<string, string> bindings, int slotCount, string[] perEpisodeVals)
    {
        for (var prevSlot = 0; prevSlot < slotCount; prevSlot++)
        {
            var prevCands = bindings[$"__slot_{prevSlot}_ep_vals"].Split('\u001F');
            if (prevCands.Length == perEpisodeVals.Length
                && prevCands.Zip(perEpisodeVals).All(static p => string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase)))
            {
                return prevSlot;
            }
        }

        return -1;
    }

    private static void FlattenJsonElement(JsonElement el, string prefix, Dictionary<string, string> target, int depth)
    {
        if (depth > 3)
        {
            return;
        }

        if (el.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in el.EnumerateObject())
            {
                var key = prefix.Length == 0 ? prop.Name : $"{prefix}.{prop.Name}";
                FlattenJsonElement(prop.Value, key, target, depth + 1);
            }
        }
        else if (el.ValueKind == JsonValueKind.String)
        {
            if (prefix.Length > 0 && el.GetString() is { Length: > 0 } s)
            {
                target[prefix] = s;
            }
        }
        else if (el.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
        {
            if (prefix.Length > 0)
            {
                target[prefix] = el.GetRawText();
            }
        }
    }

    private static void RecordSlotMetadata(
        Dictionary<string, string> bindings,
        int slotIdx,
        IReadOnlyList<CognitiveEpisodeTrace> cluster,
        string[] slotValues,
        IEnumerable<string> distinctCandidates)
    {
        var (prefixes, suffixes) = ExtractSlotDelimiters(cluster, slotValues);
        if (prefixes.Count > 0)
        {
            bindings[$"__slot_{slotIdx}_prefixes"] = string.Join('|', prefixes);
        }

        if (suffixes.Count > 0)
        {
            bindings[$"__slot_{slotIdx}_suffixes"] = string.Join('|', suffixes);
        }

        bindings[$"__slot_{slotIdx}_candidates"] = string.Join('|', distinctCandidates);
    }

    private static (HashSet<string> Prefixes, HashSet<string> Suffixes) ExtractSlotDelimiters(
        IReadOnlyList<CognitiveEpisodeTrace> cluster,
        string[] slotValues)
    {
        var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var suffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < cluster.Count; i++)
        {
            var utt = cluster[i].Utterance;
            var val = slotValues[i];
            var pos = utt.IndexOf(val, StringComparison.OrdinalIgnoreCase);
            if (pos > 0)
            {
                var prevWord = utt[..pos].TrimEnd().Split([' ', '\t', '"', '\''], StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                if (!string.IsNullOrWhiteSpace(prevWord) && prevWord.All(char.IsLetter))
                {
                    prefixes.Add(prevWord);
                }
            }

            var afterPos = pos + val.Length;
            if (pos >= 0 && afterPos < utt.Length)
            {
                var nextWord = utt[afterPos..].TrimStart().Split([' ', '\t', '.', ',', '!', '?'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(nextWord) && nextWord.All(char.IsLetter))
                {
                    suffixes.Add(nextWord);
                }
            }
        }

        return (prefixes, suffixes);
    }

    private static string BuildGroundedReplyTemplate(string sampleReply, Dictionary<string, (string RawText, string JsonLiteral, bool IsRawLiteral)> args)
        => !string.IsNullOrWhiteSpace(sampleReply)
            ? sampleReply
            : $"Executed ({string.Join(", ", args.Select(static kv => $"{kv.Key}={kv.Value.RawText}"))}).";

    private static Dictionary<string, (string RawText, string JsonLiteral, bool IsRawLiteral)>? ParseFlatJsonArgs(string argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var map = new Dictionary<string, (string, string, bool)>(StringComparer.Ordinal);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                switch (prop.Value.ValueKind)
                {
                    case JsonValueKind.String:
                        map[prop.Name] = (prop.Value.GetString() ?? string.Empty, prop.Value.GetRawText(), false);
                        break;
                    case JsonValueKind.Number:
                    case JsonValueKind.True:
                    case JsonValueKind.False:
                        var raw = prop.Value.GetRawText();
                        map[prop.Name] = (raw, raw, true);
                        break;
                    default:
                        return null;
                }
            }

            return map;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool JsonStructurallyEqual(string jsonA, string jsonB)
    {
        try
        {
            using var docA = JsonDocument.Parse(string.IsNullOrWhiteSpace(jsonA) ? "{}" : jsonA);
            using var docB = JsonDocument.Parse(string.IsNullOrWhiteSpace(jsonB) ? "{}" : jsonB);
            if (docA.RootElement.ValueKind != docB.RootElement.ValueKind)
            {
                return false;
            }

            if (docA.RootElement.ValueKind != JsonValueKind.Object)
            {
                return string.Equals(docA.RootElement.GetRawText(), docB.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);
            }

            var propsA = docA.RootElement.EnumerateObject().OrderBy(static p => p.Name, StringComparer.Ordinal).ToArray();
            var propsB = docB.RootElement.EnumerateObject().OrderBy(static p => p.Name, StringComparer.Ordinal).ToArray();
            if (propsA.Length != propsB.Length)
            {
                return false;
            }

            for (var i = 0; i < propsA.Length; i++)
            {
                if (!string.Equals(propsA[i].Name, propsB[i].Name, StringComparison.Ordinal))
                {
                    return false;
                }

                var va = propsA[i].Value.ValueKind == JsonValueKind.String ? propsA[i].Value.GetString() : propsA[i].Value.GetRawText();
                var vb = propsB[i].Value.ValueKind == JsonValueKind.String ? propsB[i].Value.GetString() : propsB[i].Value.GetRawText();
                if (!string.Equals(va, vb, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }
        catch (JsonException)
        {
            return string.Equals(jsonA?.Trim(), jsonB?.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string[] ExtractClusterIntentAnchors(
        IReadOnlyList<CognitiveEpisodeTrace> cluster,
        IReadOnlyList<CognitiveEpisodeTrace> foils)
    {
        var freq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var ep in cluster)
        {
            foreach (var kw in ConceptTokenizer.ExtractStructuralTokens(ep.Utterance))
            {
                freq[kw] = freq.GetValueOrDefault(kw) + 1;
            }
        }

        var ranked = freq
            .OrderByDescending(static kv => kv.Value)
            .ThenByDescending(static kv => kv.Key.Length)
            .Select(static kv => kv.Key)
            .ToArray();

        var discriminative = ranked
            .Where(w =>
                !foils.Any(f => f.Utterance.Contains(w, StringComparison.OrdinalIgnoreCase))
                && !Canonical32FoilCorpus.Any(c => c.Utterance.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Take(12)
            .ToArray();
        if (discriminative.Length > 0)
        {
            return discriminative;
        }

        var fallbackDiscriminative = ranked
            .Where(w => !foils.Any(f => f.Utterance.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Take(12)
            .ToArray();
        return fallbackDiscriminative.Length > 0 ? fallbackDiscriminative : [.. ranked.Take(12)];
    }

    private static string BuildToolSchemaSignature(CognitiveEpisodeTrace ep)
    {
        var sb = new StringBuilder();
        foreach (var tc in ep.ToolCalls)
        {
            sb.Append(tc.ToolName).Append('(');
            var parsed = ParseFlatJsonArgs(tc.ArgumentsJson);
            if (parsed is not null)
            {
                sb.Append(string.Join(',', parsed.Keys.OrderBy(static k => k, StringComparer.Ordinal)));
            }

            sb.Append(");");
        }

        return sb.ToString();
    }

    private static string EscapeJsonKey(string s)
        => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
