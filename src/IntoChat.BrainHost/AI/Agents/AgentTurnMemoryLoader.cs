using IntoChat.Modules.AI.Agents.Context;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Memory;
using IntoChat.Neurons;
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
        if (context.ClassOf(IBrainMemory.NeuronType) is null)
        {
            return string.Empty;
        }

        var activeScope = string.IsNullOrWhiteSpace(memoryScopeKey) ? "owner" : memoryScopeKey.Trim();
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
            logger.LogDebug(ex, "Unified IBrainMemory turn preload skipped.");
            return string.Empty;
        }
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
}
