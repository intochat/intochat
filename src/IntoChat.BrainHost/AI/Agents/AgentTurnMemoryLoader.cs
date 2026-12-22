using IntoChat.Modules.AI.Agents.Context;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Memory;
using IntoChat.Neurons;
using MemoryScope = IntoChat.Modules.AI.Memory.MemoryScope;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Agents;

internal static class AgentTurnMemoryLoader
{
    public static async Task<string> LoadMemoryBlockAsync(
        IBrain brain,
        INeuronContext context,
        BrainId brainId,
        string userMessage,
        string? explicitRecallContextKey,
        string? memoryScopeKey,
        ILogger logger,
        CancellationToken ct)
    {
        using var recallSpan = MemoryTelemetry.Source.StartActivity("memory.turn.preload");
        recallSpan?.SetTag("brain.id", brainId.Value);
        var activeScope = MemoryContextProjector.PrimaryScope(memoryScopeKey);

        if (context.ClassOf(IBrainMemory.NeuronType) is not null)
        {
            try
            {
                var unified = await brain.Get<IBrainMemory>(IBrainMemory.DefaultKey)
                    .AssembleTurnPack(userMessage, activeScope: activeScope, limit: 8, ct: ct).WaitAsync(ct).ConfigureAwait(false);
                recallSpan?.SetTag("memory.recall_lines", unified.RecalledLines.Length);
                recallSpan?.SetTag("memory.owner_rules", unified.StandingRules.Length);
                await TryWriteRecallContextAsync(brain, context, brainId, explicitRecallContextKey, unified.RecalledLines, logger, ct).ConfigureAwait(false);
                return unified.FormattedInstructionsBlock;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Unified IBrainMemory turn preload skipped; falling back to direct memory grains.");
            }
        }

        return await AssembleLegacyMemoryBlockAsync(brain, context, brainId, userMessage, activeScope, explicitRecallContextKey, recallSpan, logger, ct).ConfigureAwait(false);
    }

    private static async Task<string> AssembleLegacyMemoryBlockAsync(
        IBrain brain,
        INeuronContext context,
        BrainId brainId,
        string userMessage,
        string activeScope,
        string? explicitRecallContextKey,
        System.Diagnostics.Activity? recallSpan,
        ILogger logger,
        CancellationToken ct)
    {
        var packTask = TryRecallPackAsync(brain, userMessage, activeScope, logger, ct);
        var personalTask = TryBuildPersonalTurnContextAsync(brain, context, userMessage, logger, ct);
        var sliceTask = TryReadUserSliceAsync(brain, context, activeScope, logger, ct);
        await Task.WhenAll(packTask, personalTask, sliceTask).ConfigureAwait(false);
        var projected = MemoryContextProjector.Project(await packTask.ConfigureAwait(false), await personalTask.ConfigureAwait(false), await sliceTask.ConfigureAwait(false), limit: 8);
        await TryWriteRecallContextAsync(brain, context, brainId, explicitRecallContextKey, projected.RecalledLines, logger, ct).ConfigureAwait(false);
        recallSpan?.SetTag("memory.recall_lines", projected.RecalledLines.Length);
        recallSpan?.SetTag("memory.owner_rules", projected.StandingRules.Length);
        return projected.FormattedInstructionsBlock;
    }

    private static async Task TryWriteRecallContextAsync(
        IBrain brain, INeuronContext context, BrainId brainId, string? explicitRecallContextKey, string[] recalledLines, ILogger logger, CancellationToken ct)
    {
        if (explicitRecallContextKey is null || recalledLines.Length == 0 || context.ClassOf("agent-context") is null)
        {
            return;
        }

        try
        {
            var ctx = brain.Get<IAgentContext>(ConversationSupport.NormalizeContextNeuronId(brainId, explicitRecallContextKey));
            await ctx.Set(new ContextEntry("recall", string.Join('\n', recalledLines), [], [])).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Writing seated memory recall context failed.");
        }
    }

    private static async Task<MemoryRecallPack?> TryRecallPackAsync(IBrain brain, string userMessage, string activeScope, ILogger logger, CancellationToken ct)
    {
        try
        {
            var scopes = MemoryContextProjector.ReadScopes(activeScope);
            if (scopes.Length <= 1)
            {
                return await brain.Get<IMemory>(activeScope).RecallPack(userMessage, activeScope: activeScope, limit: 8).WaitAsync(ct).ConfigureAwait(false);
            }

            var results = await Task.WhenAll(scopes.Select(scope => brain.Get<IMemory>(scope).RecallPack(userMessage, activeScope: activeScope, limit: 8).WaitAsync(ct))).ConfigureAwait(false);
            return MergeRecallPacks(results);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Memory recall skipped during turn setup.");
            return null;
        }
    }

    private static MemoryRecallPack MergeRecallPacks(MemoryRecallPack[] parts)
    {
        var rules = new List<MemoryNote>();
        var items = new List<MemoryRecallHit>();
        var seenRules = new HashSet<string>(StringComparer.Ordinal);
        var seenItems = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            foreach (var rule in part.OwnerRules)
            {
                if (seenRules.Add($"{rule.Scope}#{rule.Id}"))
                {
                    rules.Add(rule);
                }
            }

            foreach (var hit in part.RecalledItems)
            {
                if (seenItems.Add(hit.Id))
                {
                    items.Add(hit);
                }
            }
        }

        return new MemoryRecallPack([.. rules.OrderByDescending(static r => r.Importance).Take(8)], [.. items.OrderByDescending(static i => i.Score).Take(8)]);
    }

    private static async Task<PersonalTurnContext?> TryBuildPersonalTurnContextAsync(IBrain brain, INeuronContext context, string userMessage, ILogger logger, CancellationToken ct)
    {
        if (context.ClassOf("ai.personal-memory") is null)
        {
            return null;
        }

        try
        {
            return await brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).BuildTurnContext(userMessage, limit: 8, ct: ct).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Unified Qdrant/RelateDB pre-turn recall skipped during turn setup.");
            return null;
        }
    }

    private static async Task<string?> TryReadUserSliceAsync(IBrain brain, INeuronContext context, string activeScope, ILogger logger, CancellationToken ct)
    {
        if (context.ClassOf(IWorkingMemory.NeuronType) is null)
        {
            return null;
        }

        try
        {
            var companionKey = MemoryScope.TryParseKey(activeScope, out var scope) && scope.IsAgentAssignable ? activeScope : IWorkingMemory.DefaultKey;
            var slice = await brain.Get<IWorkingMemory>(companionKey).GetSlice(WorkingMemorySliceKind.User).WaitAsync(ct).ConfigureAwait(false);
            return slice?.Content;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "WorkingMemory User slice read skipped during turn setup.");
            return null;
        }
    }
}
