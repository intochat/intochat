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
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

/// <summary>
/// Official <see cref="Microsoft.Agents.AI.AIContextProvider"/> integrating Graph B resonant <see cref="EngineeringPlaybook"/>s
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
    public sealed record PreTurnOutcome(
        bool HandledBySystemOne,
        string? FastPathModelId,
        string? SingleToolName,
        string? ResonantPlaybookInstructions,
        SystemOneHint? PreferredToolHint);

    public static async Task<PreTurnOutcome> EvaluatePreTurnAsync(
        BrainId brain,
        string recallQuery,
        string replyId,
        string conversationKey,
        Said? currentSaid,
        string[] contracts,
        AgentDefinition? seated,
        IServiceProvider? scopedServices,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        IConversation conversation,
        CancellationToken ct)
    {
        var coordinator = scopedServices?.GetService<BrainResonanceCoordinator>();
        if (coordinator is null || string.IsNullOrWhiteSpace(recallQuery))
        {
            return new PreTurnOutcome(false, null, null, null, null);
        }

        var memoryEmbedder = scopedServices?.GetService<IMemoryEmbedder>();
        var attachmentStore = scopedServices?.GetService<FileAttachmentStore>();
        var casStore = scopedServices?.GetService<IBrainCasStore>();

        if (BrainResonanceCoordinator.IsExplicitUserOverride(recallQuery))
        {
            var overrideVec = memoryEmbedder is not null
                ? await memoryEmbedder.EmbedAsync(recallQuery, ct).ConfigureAwait(false)
                : HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery);
            await coordinator.RecordSystemTwoEpisodeAsync(
                brain,
                replyId,
                recallQuery,
                "Applied standing inhibitory override.",
                [],
                overrideVec,
                modality: currentSaid?.Attachments is { Length: > 0 } ? "multimodal" : "chat",
                environmentAnchor: conversationKey,
                ct: ct).ConfigureAwait(false);
            return new PreTurnOutcome(false, null, null, null, null);
        }

        var extraAttachmentSeeds = await HashAttachmentsIntoCasSeedsAsync(brain, currentSaid, attachmentStore, casStore, ct).ConfigureAwait(false);
        var nowUnixMs = (scopedServices?.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds();
        var ctxRay = new ContextNode(
            $"ctx:{replyId}",
            nowUnixMs,
            currentSaid?.Attachments is { Length: > 0 } ? "multimodal" : "chat",
            conversationKey);

        // Zero-network local deterministic compass first (< 2 ms), falling back to parallel semantic compasses on paraphrases
        float[][] localCompasses = [HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery)];
        var decision = await coordinator.TryResolveSystemOneTurnAsync(brain, recallQuery, localCompasses, ctxRay, extraAttachmentSeeds, ct).ConfigureAwait(false);

        if (!decision.HitFastPath && memoryEmbedder is not null)
        {
            var remoteCompasses = (await memoryEmbedder.EmbedParallelCompassesAsync(recallQuery, ct).ConfigureAwait(false))
                .Select(static c => c.Vector)
                .ToArray();
            if (remoteCompasses.Length > 0)
            {
                decision = await coordinator.TryResolveSystemOneTurnAsync(brain, recallQuery, remoteCompasses, ctxRay, extraAttachmentSeeds, ct).ConfigureAwait(false);
            }
        }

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
                contracts,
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

        var hint = decision.PreferredToolHints is { Length: > 0 } pbTools
            ? new SystemOneHint(pbTools[0], 0.94)
            : null;
        var sc = coordinator.GetReadinessScorecard(brain);
        var meterLine = $"[GI Turn Meter: GraphB={sc.NodeCount} nodes / {sc.EdgeCount} synapses | Tier0Rules={sc.PromotedRuleCount} | Offload={sc.System1OffloadPercent:F1}% | Gate={decision.ElapsedMilliseconds:F1}ms — execute directly with woken playbook/tools; avoid redundant tools_search or blind repo scans.]";
        var combinedContext = string.IsNullOrWhiteSpace(decision.ResonantPlaybookBlock)
            ? meterLine
            : meterLine + "\n" + decision.ResonantPlaybookBlock;
        return new PreTurnOutcome(
            HandledBySystemOne: false,
            FastPathModelId: null,
            SingleToolName: null,
            ResonantPlaybookInstructions: combinedContext,
            PreferredToolHint: hint);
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
        CancellationToken ct)
    {
        var coordinator = scopedServices?.GetService<BrainResonanceCoordinator>();
        if (coordinator is null || string.IsNullOrWhiteSpace(recallQuery))
        {
            return;
        }

        var memoryEmbedder = scopedServices?.GetService<IMemoryEmbedder>();
        var epVec = memoryEmbedder is not null
            ? await memoryEmbedder.EmbedAsync(recallQuery, ct).ConfigureAwait(false)
            : HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery);

        await coordinator.RecordSystemTwoEpisodeAsync(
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

    private static async Task<bool> TryExecuteReflexCallsAsync(
        SystemOneGateDecision decision,
        IServiceProvider? scopedServices,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        IConversation conversation,
        string conversationKey,
        string replyId,
        string[] contracts,
        AgentDefinition? seated,
        CancellationToken ct)
    {
        var completedStepOutputs = new List<Dictionary<string, string>>(decision.PlannedCalls.Count);
        if (decision.PlannedCalls.Count > 0)
        {
            var surface = scopedServices?.GetService<NeuronSurface>();
            using var callerScope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
            if (surface is null || !surface.CanObserve)
            {
                return false;
            }

            var composed = contracts.Select(surface.CurrentName).Distinct(StringComparer.Ordinal).ToArray();
            var hosted = (await surface.Contracts(ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
            composed = [.. composed.Where(hosted.Contains)];
            if (composed.Length == 0)
            {
                return false;
            }

            var restricted = await surface.Restrict(composed, ct).ConfigureAwait(false);
            Type[] contractTypes = [.. composed.Select(surface.FindContract)];
            var memoryScopeKey = seated?.MemoryScopeKey ?? "memory/bots/ino";
            Dictionary<string, ContractTool> availableTools;
            using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
            {
                availableTools = AgentTools.For(edge, restricted, contractTypes, conversationKey, memoryScopeKey)
                    .ToDictionary(static t => t.Name, StringComparer.Ordinal);
            }

            if (decision.PlannedCalls.Any(p => !availableTools.ContainsKey(p.ToolOrContractName)))
            {
                return false;
            }

            var idx = 0;
            foreach (var planned in decision.PlannedCalls)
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

        var rawReply = string.IsNullOrWhiteSpace(decision.GroundedReplyText) ? "Done." : decision.GroundedReplyText;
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
