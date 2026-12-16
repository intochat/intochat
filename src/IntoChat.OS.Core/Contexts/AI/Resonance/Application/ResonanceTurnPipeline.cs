using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

/// <summary>
/// Official <see cref="Microsoft.Agents.AI.AIContextProvider"/> integrating Graph B resonant Knot topology
/// directly into <see cref="ChatClientAgent"/>'s pre-turn invocation pipeline (<c>ProvideAIContextAsync</c>).
/// </summary>
internal sealed class ResonanceContextProvider(string? resonantPlaybookInstructions) : AIContextProvider
{
    public string? ResonantPlaybookInstructions => resonantPlaybookInstructions;

    protected override ValueTask<AIContext> ProvideAIContextAsync(InvokingContext context, CancellationToken cancellationToken = default)
        => new(new AIContext
        {
            Instructions = string.IsNullOrWhiteSpace(resonantPlaybookInstructions) ? null : resonantPlaybookInstructions,
        });
}

/// <summary>
/// Application Service orchestrating pre-turn Tier-0 System-1 reflex execution, multimodal CAS attachment seeding,
/// and post-turn System-2 episode/override recording so <see cref="AgentTurnEngineNeuron"/> stays clean and focused.
/// </summary>
internal static class ResonanceTurnPipeline
{
    public sealed record SystemOneResolution(
        SystemOneGateDecision Decision,
        string InstructionsBlock,
        string[] PreferredTools);

    /// <summary>
    /// The one pre-turn System-1 evaluation: local compasses, the remote-compass fallback when the wave is weak,
    /// the GI meter line, woken [Ref Previews], and preferred tool hints. Used by
    /// <see cref="ResonanceFieldNeuron.PrepareTurn"/> and the coordinator facade path in this pipeline.
    /// </summary>
    public static async Task<SystemOneResolution> ResolveSystemOneAsync(
        IBrainMindHost mind,
        BrainId brain,
        string utterance,
        ContextKnot contextRay,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds,
        IMemoryEmbedder? memoryEmbedder,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
    {
        float[][] localCompasses = [HybridMemoryEmbedder.LocalDeterministicEmbed(utterance)];
        var decision = await mind.TryResolveSystemOneTurnAsync(brain, utterance, localCompasses, contextRay, extraSeeds, ct).ConfigureAwait(false);

        var arena = await mind.ArenaFor(brain).ConfigureAwait(false);
        if (!decision.HitFastPath
            && memoryEmbedder is not null
            && ShouldFallbackToRemoteCompasses(decision, arena))
        {
            var remoteCompasses = (await memoryEmbedder.EmbedParallelCompassesAsync(utterance, ct).ConfigureAwait(false))
                .Select(static c => c.Vector)
                .ToArray();
            if (remoteCompasses.Length > 0)
            {
                decision = await mind.TryResolveSystemOneTurnAsync(brain, utterance, remoteCompasses, contextRay, extraSeeds, ct).ConfigureAwait(false);
            }
        }

        if (decision.HitFastPath)
        {
            return new SystemOneResolution(decision, string.Empty, decision.PreferredToolHints ?? []);
        }

        var sc = await mind.GetReadinessScorecard(brain).ConfigureAwait(false);
        var meterLine = $"[GI Meter: Knots={sc.KnotCount} Edges={sc.EdgeCount} Rules={sc.PromotedRuleCount} Offload={sc.System1OffloadPercent:F1}% Gate={decision.ElapsedMilliseconds:F1}ms. Use woken topology directly.]";
        var refPreviews = await HydrateWokenRefPreviewsCoreAsync(brain, utterance, decision.Wave, vectorStore, ct).ConfigureAwait(false);
        var combinedContext = string.IsNullOrWhiteSpace(decision.ResonantTopologyBlock)
            ? meterLine
            : meterLine + "\n" + decision.ResonantTopologyBlock;
        if (!string.IsNullOrWhiteSpace(refPreviews))
        {
            combinedContext += "\n" + refPreviews;
        }

        var preferredTools = decision.PreferredToolHints
            ?? ExtractResonantToolHints(decision.ResonantTopologyBlock)
            ?? [];
        return new SystemOneResolution(decision, combinedContext, preferredTools);
    }
    public sealed record PreTurnOutcome(
        bool HandledBySystemOne,
        string? FastPathModelId,
        string? SingleToolName,
        string? ResonantPlaybookInstructions,
        SystemOneHint? PreferredToolHint,
        string[]? PreferredToolNames = null,
        bool ArchitecturePlanVerified = true,
        string? ArchitecturePlanGateAction = null,
        string[]? PreflightDocUrls = null);

    public static async Task<PreTurnOutcome> EvaluatePreTurnAsync(
        BrainId brain,
        string recallQuery,
        string replyId,
        string conversationKey,
        Said? currentSaid,
        AgentDefinition? seated,
        IServiceProvider? scopedServices,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        IConversation conversation,
        IResonanceField? resonanceField,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(recallQuery))
        {
            return new PreTurnOutcome(false, null, null, null, null);
        }

        var attachmentStore = scopedServices?.GetService<FileAttachmentStore>();
        var casStore = scopedServices?.GetService<IBrainCasStore>();
        var extraAttachmentSeeds = await HashAttachmentsIntoCasSeedsAsync(brain, currentSaid, attachmentStore, casStore, ct).ConfigureAwait(false);
        var modality = currentSaid?.Attachments is { Length: > 0 } ? "multimodal" : "chat";
        var preflight = await RunCodingPreflightAndGateAsync(brain, recallQuery, scopedServices, edge, capturedCaller, ct).ConfigureAwait(false);

        if (resonanceField is not null)
        {
            var pack = await resonanceField.PrepareTurn(
                recallQuery,
                conversationKey,
                modality,
                extraAttachmentSeeds.Count > 0 ? [.. extraAttachmentSeeds.Select(static s => s.NodeId)] : null,
                ct).ConfigureAwait(false);

            if (pack.HitSystemOne)
            {
                var plannedWire = pack.PlannedCalls
                    .Select(static c => new IntoChat.OS.Sandbox.Wire.PlannedRuleCapabilityWire(c.ToolName, c.ArgumentsJson))
                    .ToArray();
                var executed = await TryExecuteReflexCallsCoreAsync(
                    plannedWire,
                    pack.GroundedReplyText,
                    scopedServices,
                    edge,
                    capturedCaller,
                    conversation,
                    conversationKey,
                    replyId,
                    seated,
                    ct).ConfigureAwait(false);
                if (executed)
                {
                    var singleTool = plannedWire.Length == 1 ? plannedWire[0].ToolOrContractName : null;
                    return new PreTurnOutcome(
                        HandledBySystemOne: true,
                        FastPathModelId: $"gi-system1:{pack.WinningRuleId}",
                        SingleToolName: singleTool,
                        ResonantPlaybookInstructions: null,
                        PreferredToolHint: null);
                }
            }

            var grainHint = pack.PreferredTools is { Length: > 0 } gTools ? new SystemOneHint(gTools[0], 0.94) : null;
            return new PreTurnOutcome(
                HandledBySystemOne: false,
                FastPathModelId: null,
                SingleToolName: null,
                ResonantPlaybookInstructions: AppendPreflightBlock(pack.ExpertiseInstructionsBlock, preflight.Block),
                PreferredToolHint: grainHint,
                PreferredToolNames: pack.PreferredTools,
                ArchitecturePlanVerified: preflight.PlanVerified,
                ArchitecturePlanGateAction: preflight.PlanAction,
                PreflightDocUrls: preflight.DocUrls);
        }

        var coordinator = scopedServices?.GetService<BrainResonanceCoordinator>();
        if (coordinator?.HostFor(brain) is not { } mind)
        {
            return new PreTurnOutcome(false, null, null, null, null);
        }

        var memoryEmbedder = scopedServices?.GetService<IMemoryEmbedder>();
        var nowUnixMs = (scopedServices?.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds();
        var ctxRay = new ContextKnot($"ctx:{replyId}", nowUnixMs, modality, conversationKey);

        var resolved = await ResolveSystemOneAsync(
            mind,
            brain,
            recallQuery,
            ctxRay,
            extraAttachmentSeeds,
            memoryEmbedder,
            scopedServices?.GetService<IBrainVectorStore>(),
            ct).ConfigureAwait(false);
        var decision = resolved.Decision;

        if (decision.HitFastPath)
        {
            var executed = await TryExecuteReflexCallsAsync(
                decision,
                scopedServices,
                edge,
                capturedCaller,
                conversation,
                conversationKey,
                replyId,
                seated,
                ct).ConfigureAwait(false);

            if (executed)
            {
                var singleTool = decision.PlannedCalls.Count == 1 ? decision.PlannedCalls[0].ToolOrContractName : null;
                return new PreTurnOutcome(
                    HandledBySystemOne: true,
                    FastPathModelId: $"gi-system1:{decision.WinningRuleId}",
                    SingleToolName: singleTool,
                    ResonantPlaybookInstructions: null,
                    PreferredToolHint: null);
            }
        }

        var hint = resolved.PreferredTools is { Length: > 0 } pbTools
            ? new SystemOneHint(pbTools[0], 0.94)
            : null;

        return new PreTurnOutcome(
            HandledBySystemOne: false,
            FastPathModelId: null,
            SingleToolName: null,
            ResonantPlaybookInstructions: AppendPreflightBlock(resolved.InstructionsBlock, preflight.Block),
            PreferredToolHint: hint,
            ArchitecturePlanVerified: preflight.PlanVerified,
            ArchitecturePlanGateAction: preflight.PlanAction,
            PreflightDocUrls: preflight.DocUrls);
    }

    internal static async Task<(bool PlanVerified, string? PlanAction, string[]? DocUrls, string? Block)> RunCodingPreflightAndGateAsync(
        BrainId brain,
        string recallQuery,
        IServiceProvider? scopedServices,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        CancellationToken ct)
    {
        try
        {
            var perceptionSvc = scopedServices?.GetService<EntityPerceptionService>() ?? new EntityPerceptionService();
            var perception = await perceptionSvc.InspectCodeTaskAsync(string.Empty, recallQuery, ct).ConfigureAwait(false);
            var sdks = perception.DetectedSdks ?? [];
            if (sdks.Length == 0 && perception.EstimatedFileFanOut <= 2)
            {
                return (true, null, null, null);
            }

            var planAction = perception.EstimatedFileFanOut <= 2 || recallQuery.Contains("OwnedPaths", StringComparison.OrdinalIgnoreCase)
                ? "instant-edit"
                : "architect-plan-required";
            var planVerified = !string.Equals(planAction, "architect-plan-required", StringComparison.Ordinal);

            string[]? docUrls = null;
            var lines = new List<string>(4);
            var proxies = scopedServices?.GetService<INeuronProxies>();

            if (proxies is not null)
            {
                using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;

                try
                {
                    var gate = proxies.Get<IDecisionGate>(new NeuronId(brain, "ai.decision-gate", IDecisionGate.DefaultKey));
                    var gateRes = await gate.EvaluateAsync(
                        new DecisionStimulus("swe.architecture-gate", recallQuery, ["instant-edit", "architect-plan-required"], perception.Vector, perception.Representation),
                        ct).ConfigureAwait(false);
                    if (!gateRes.Abstained && !string.IsNullOrWhiteSpace(gateRes.ChosenAction))
                    {
                        planAction = gateRes.ChosenAction;
                        planVerified = !string.Equals(planAction, "architect-plan-required", StringComparison.Ordinal);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    System.Diagnostics.Trace.TraceInformation($"DecisionGate preflight skipped: {ex.Message}");
                }

                if (sdks.Length > 0)
                {
                    try
                    {
                        var docs = proxies.Get<IDocumentationEntity>(new NeuronId(brain, "ai.entity.docs", IDocumentationEntity.DefaultKey));
                        var hits = await docs.SearchOfficialDocsAsync(string.Join(' ', sdks), maxResults: 2, ct).ConfigureAwait(false);
                        if (hits.Length > 0)
                        {
                            docUrls = [.. hits.Select(static h => h.Url).Where(static u => !string.IsNullOrWhiteSpace(u))];
                            lines.Add($"[OfficialDocsPreflight: {string.Join("; ", hits.Select(static h => $"{h.Title} ({h.Url})"))}]");
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        System.Diagnostics.Trace.TraceInformation($"Documentation preflight skipped: {ex.Message}");
                    }
                }
            }

            lines.Add($"[ArchitecturePlanGate: action={planAction}, fanOut={perception.EstimatedFileFanOut}, sdks={string.Join(",", sdks)}]");
            return (planVerified, planAction, docUrls, string.Join('\n', lines));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation($"RunCodingPreflightAndGateAsync skipped: {ex.Message}");
            return (true, null, null, null);
        }
    }

    private static string? AppendPreflightBlock(string? baseBlock, string? preflightBlock)
    {
        if (string.IsNullOrWhiteSpace(preflightBlock))
        {
            return baseBlock;
        }

        return string.IsNullOrWhiteSpace(baseBlock) ? preflightBlock : $"{baseBlock}\n{preflightBlock}";
    }

    internal static string[]? ExtractResonantToolHints(string? resonantPlaybookInstructions)
    {
        if (string.IsNullOrWhiteSpace(resonantPlaybookInstructions))
        {
            return null;
        }

        foreach (var rawLine in resonantPlaybookInstructions.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawLine.StartsWith("Tools: ", StringComparison.Ordinal))
            {
                var parsed = rawLine["Tools: ".Length..]
                    .Split("->", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(static t => t.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                return parsed.Length > 0 ? parsed : null;
            }
        }

        return null;
    }

    internal static bool ShouldFallbackToRemoteCompasses(SystemOneGateDecision localDecision, ResonanceArena arena)
    {
        // When promoted rules exist and either a candidate rule was close or no structural topology woke up yet,
        // run parallel semantic compasses so paraphrased System-1 reflex utterances still hit fast-path.
        if (arena.Rules.Count > 0 && !string.IsNullOrWhiteSpace(localDecision.WinningRuleId))
        {
            return true;
        }

        var strongStructuralHits = localDecision.Wave.ActiveKnots.Count(static k =>
            k.Activation >= 0.55f
            && (k.KnotId.StartsWith("ref:", StringComparison.Ordinal)
                || k.KnotId.StartsWith("zettel:", StringComparison.Ordinal)
                || k.KnotId.StartsWith("skill:", StringComparison.Ordinal)));

        if (strongStructuralHits >= 2 && !string.IsNullOrWhiteSpace(localDecision.ResonantTopologyBlock))
        {
            return false;
        }

        return arena.Rules.Count > 0 || string.IsNullOrWhiteSpace(localDecision.ResonantTopologyBlock);
    }

    internal static async Task<string?> HydrateWokenRefPreviewsCoreAsync(
        BrainId brain,
        string recallQuery,
        ResonanceWaveResult wave,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
    {
        if (vectorStore is null || wave.ActiveKnots.Count == 0)
        {
            return null;
        }

        var wokenRefs = wave.ActiveKnots
            .Where(static k => k.Activation >= 0.50f && k.KnotId.StartsWith("ref:", StringComparison.Ordinal))
            .Take(4)
            .Select(static k => k.KnotId)
            .ToHashSet(StringComparer.Ordinal);
        if (wokenRefs.Count == 0)
        {
            return null;
        }

        try
        {
            var localVec = HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery);
            var hits = await vectorStore.SearchTopKAsync(brain, "gi_ingest_files", localVec, recallQuery, filter: null, topK: 8, ct).ConfigureAwait(false);
            var matched = hits
                .Where(h => wokenRefs.Contains(h.EntryId) && !string.IsNullOrWhiteSpace(h.Text))
                .Take(3)
                .ToArray();
            if (matched.Length == 0)
            {
                return null;
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("[Ref Previews]");
            foreach (var hit in matched)
            {
                var snippet = hit.Text.Length <= 360 ? hit.Text.Trim() : hit.Text[..360].Trim() + "…";
                sb.Append("--- ").Append(hit.Title).AppendLine(" ---");
                sb.AppendLine(snippet);
            }

            return sb.ToString().TrimEnd();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public static async Task RecordPostTurnAsync(
        BrainId brain,
        string replyId,
        string recallQuery,
        string fullReplyText,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolTraces,
        Said? currentSaid,
        string conversationKey,
        IServiceProvider? scopedServices,
        IResonanceField? resonanceField,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(recallQuery))
        {
            return;
        }

        var modality = currentSaid?.Attachments is { Length: > 0 } ? "multimodal" : "chat";
        if (resonanceField is not null)
        {
            var calls = toolTraces
                .Select(static t => new ResonanceEpisodeToolCall(t.ToolName, t.ArgumentsJson, t.ResultJson))
                .ToArray();
            await resonanceField.RecordEpisode(
                replyId,
                recallQuery,
                fullReplyText,
                calls,
                modality,
                conversationKey,
                ct).ConfigureAwait(false);
            return;
        }

        var coordinator = scopedServices?.GetService<BrainResonanceCoordinator>();
        if (coordinator?.HostFor(brain) is not { } mind)
        {
            return;
        }

        var memoryEmbedder = scopedServices?.GetService<IMemoryEmbedder>();
        var epVec = memoryEmbedder is not null
            ? await memoryEmbedder.EmbedAsync(recallQuery, ct).ConfigureAwait(false)
            : HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery);

        await mind.RecordSystemTwoEpisodeAsync(
            brain,
            replyId,
            recallQuery,
            fullReplyText,
            toolTraces,
            epVec,
            modality: currentSaid?.Attachments is { Length: > 0 } ? "multimodal" : "chat",
            environmentAnchor: conversationKey,
            ct: ct).ConfigureAwait(false);
    }

    private static async Task<List<(string NodeId, float Activation)>> HashAttachmentsIntoCasSeedsAsync(
        BrainId brain,
        Said? currentSaid,
        FileAttachmentStore? attachmentStore,
        IBrainCasStore? casStore,
        CancellationToken ct)
    {
        var seeds = new List<(string, float)>();
        if (currentSaid?.Attachments is not { Length: > 0 } attachments || attachmentStore is null)
        {
            return seeds;
        }

        foreach (var att in attachments)
        {
            var stored = await attachmentStore.TryReadAsync(brain, att.Id, ct).ConfigureAwait(false);
            if (stored is null || stored.Bytes.Length == 0)
            {
                continue;
            }

            var shaHex = casStore is not null
                ? await casStore.PutContentAsync(brain, stored.Bytes, ct).ConfigureAwait(false)
                : Convert.ToHexStringLower(SHA256.HashData(stored.Bytes));
            seeds.Add(($"cas:file:{shaHex[..16]}", 0.95f));
        }

        return seeds;
    }

    private static Task<bool> TryExecuteReflexCallsAsync(
        SystemOneGateDecision decision,
        IServiceProvider? scopedServices,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        IConversation conversation,
        string conversationKey,
        string replyId,
        AgentDefinition? seated,
        CancellationToken ct)
        => TryExecuteReflexCallsCoreAsync(
            decision.PlannedCalls,
            decision.GroundedReplyText,
            scopedServices,
            edge,
            capturedCaller,
            conversation,
            conversationKey,
            replyId,
            seated,
            ct);

    private static async Task<bool> TryExecuteReflexCallsCoreAsync(
        IReadOnlyList<IntoChat.OS.Sandbox.Wire.PlannedRuleCapabilityWire> plannedCalls,
        string? groundedReplyText,
        IServiceProvider? scopedServices,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        IConversation conversation,
        string conversationKey,
        string replyId,
        AgentDefinition? seated,
        CancellationToken ct)
    {
        var completedStepOutputs = new List<Dictionary<string, string>>(plannedCalls.Count);
        if (plannedCalls.Count > 0)
        {
            var surface = scopedServices?.GetService<NeuronSurface>();
            using var callerScope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
            if (surface is null || !surface.CanObserve || AgentTools.AgentCaller(edge, conversationKey) is not { } agentCaller)
            {
                return false;
            }

            // The reflex calls resolve against the same caller-derived live surface the turn loop offers the model.
            var callableSurface = await surface.ForCallerAsync(agentCaller, ct).ConfigureAwait(false);
            var composed = await callableSurface.Contracts(ct).ConfigureAwait(false);
            if (composed.Count == 0)
            {
                return false;
            }

            var restricted = callableSurface.Restrict(composed);
            Type[] contractTypes = [.. composed.Select(callableSurface.FindContract).Distinct()];
            var memoryScopeKey = seated?.MemoryScopeKey ?? "memory/bots/ino";
            Dictionary<string, ContractTool> availableTools;
            using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
            {
                availableTools = AgentTools.For(edge, restricted, contractTypes, conversationKey, memoryScopeKey)
                    .ToDictionary(static t => t.Name, StringComparer.Ordinal);
            }

            if (plannedCalls.Any(p => !availableTools.ContainsKey(p.ToolOrContractName)))
            {
                return false;
            }

            var idx = 0;
            foreach (var planned in plannedCalls)
            {
                idx++;
                var callId = $"gi-s1-{replyId}-{idx}";
                var tool = availableTools[planned.ToolOrContractName];
                var resolvedArgsJson = BrainResonanceCoordinator.ResolveStepDataflowPlaceholders(
                    planned.ArgumentsJson,
                    completedStepOutputs,
                    escapeForJson: true);
                var argsDict = ParseFlatAIFunctionArgs(resolvedArgsJson);
                await conversation.RecordToolCall(replyId, callId, tool.Name, resolvedArgsJson, ct).ConfigureAwait(false);

                try
                {
                    object? toolRes;
                    using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
                    {
                        toolRes = await tool.InvokeAsync(argsDict, ct).ConfigureAwait(false);
                    }

                    var serialized = ToolJson.Serialize(toolRes);
                    completedStepOutputs.Add(BrainResonanceCoordinator.ExtractFlatJsonResultFields(serialized));
                    await conversation.RecordToolResult(replyId, callId, tool.Name, serialized, ok: true, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    await conversation.RecordToolResult(replyId, callId, tool.Name, ex.Message, ok: false, ct).ConfigureAwait(false);
                    return false;
                }
            }
        }

        var rawReply = string.IsNullOrWhiteSpace(groundedReplyText) ? "Done." : groundedReplyText;
        var replyText = BrainResonanceCoordinator.ResolveStepDataflowPlaceholders(rawReply, completedStepOutputs, escapeForJson: false);
        await conversation.StreamDelta(replyId, replyText, ct).ConfigureAwait(false);
        return true;
    }

    private static AIFunctionArguments ParseFlatAIFunctionArgs(string argsJson)
    {
        var args = new AIFunctionArguments();
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return args;
        }

        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return args;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                args[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number when prop.Value.TryGetInt64(out var l) => l,
                    JsonValueKind.Number when prop.Value.TryGetDouble(out var d) => d,
                    _ => prop.Value.Clone(),
                };
            }
        }
        catch (JsonException)
        {
        }

        return args;
    }
}
