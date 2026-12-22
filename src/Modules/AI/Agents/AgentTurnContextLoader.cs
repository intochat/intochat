using System.Text;
using IntoChat.OS.Access;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI.Agents;

internal static class AgentTurnContextLoader
{
    public static async Task<bool> IsPosturePausedAsync(IBrain brain, INeuronContext context, BrainId brainId, ILogger logger)
    {
        if (context.ClassOf("agent-context") is null)
        {
            return false;
        }

        try
        {
            var postureId = ConversationSupport.NormalizeContextNeuronId(brainId, SecurityPosture.Key);
            var posture = await brain.Get<IAgentContext>(postureId).Read().ConfigureAwait(false);
            return posture.Entries.Any(AgentTurnHelpers.IsTrustedInterrupt);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "ai.turn-engine posture check skipped.");
            return false;
        }
    }

    public static async Task<(Caller? CapturedCaller, string? Refusal)> ResolveCallerAsync(
        INeuronContext context,
        BrainId brainId,
        bool isSharedRoom,
        EdgeAuthority? edge,
        IServiceProvider? scopedServices,
        string? originPersonAccount,
        string replyId,
        string conversationKey,
        ILogger logger,
        CancellationToken turnCt)
    {
        var capturedCaller = context.Caller;
        if (isSharedRoom || edge is null)
        {
            return (capturedCaller, null);
        }

        if (capturedCaller?.Actor is Actor.App { For: { } forPerson } && capturedCaller.Brain == brainId)
        {
            return (edge.Agent(forPerson, brainId, replyId), null);
        }

        if (capturedCaller?.For is not null)
        {
            return (capturedCaller, null);
        }

        return await ResolvePersonFromIdentityAsync(edge, scopedServices, brainId, originPersonAccount, conversationKey, logger, turnCt).ConfigureAwait(false);
    }

    public static async Task<SystemOneHint?> TryResolveSystemOneHintAsync(
        IBrain brain, INeuronContext context, IServiceProvider? services, string userMessage, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(userMessage) || context.ClassOf("ai.venn") is null)
        {
            return null;
        }

        var options = services?.GetService<IOptions<AIOptions>>()?.Value.SystemOne;
        if (options is { FastPath: false })
        {
            return null;
        }

        var minConfidence = options?.FastPathConfidence ?? 0.92;
        try
        {
            var choice = await brain.Get<IVennSystemOne>(MemoryConsolidationNeuron.ToolPrecedentsKey).ChooseForText(userMessage).ConfigureAwait(false);
            return !choice.Abstained && !string.IsNullOrWhiteSpace(choice.ChosenAction) && choice.Confidence >= minConfidence
                ? new SystemOneHint(choice.ChosenAction, choice.Confidence)
                : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "System-1 tool precedent lookup skipped.");
            return null;
        }
    }

    public static async Task<string> LoadCodebaseBlockAsync(IBrain brain, INeuronContext context, BrainId brainId, ILogger logger, CancellationToken ct)
    {
        try
        {
            if (context.ClassOf("codebase.session") is null)
            {
                return string.Empty;
            }

            var state = await brain.Get<ICodebaseSession>(ICodebaseSession.Key(brainId)).State(ct).ConfigureAwait(false);
            if (state.Selection is not { } selection || selection.Kind == CodebaseSelectionKind.None)
            {
                return string.Empty;
            }

            var active = (state.Tasks ?? []).Where(static t => t.IsActive).Take(6).ToArray();
            var lines = new StringBuilder().Append("Codebase session pointer:").AppendLine().Append("- ").AppendLine(selection.Describe());
            if (!string.IsNullOrWhiteSpace(state.Repository))
            {
                lines.Append("- Repository: ").AppendLine(state.Repository);
            }

            if (active.Length > 0)
            {
                lines.Append("- Open tasks: ").AppendLine(string.Join("; ", active.Select(static t => $"{t.WorkId} [{t.Phase}] {t.Title} ({t.Done}/{t.Total})")));
            }

            return lines.ToString().Trim();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "The codebase session selection block was skipped for this turn.");
            return string.Empty;
        }
    }

    public static async Task<string> LoadOrchestrationsRadarAsync(IBrain brain, INeuronContext context, ILogger logger, CancellationToken ct)
    {
        if (context.ClassOf("ai.orchestrator") is null) { return string.Empty; }
        try
        {
            var items = await brain.Get<IOrchestrator>(IOrchestrator.IndexKey).Active(includeRecentTerminal: false, ct).ConfigureAwait(false);
            return AgentTurnHelpers.FormatOrchestrationsRadar(items);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Orchestrations radar block skipped for this turn.");
            return string.Empty;
        }
    }

    public static Task<string?> TryBeginTurnWorkAsync(IBrain brain, INeuronContext context, bool isSharedRoom, string handle, string recallQuery, string replyId, int maxTurnSteps, string conversationKey, ILogger logger, CancellationToken ct)
    {
        _ = (brain, context, isSharedRoom, handle, recallQuery, replyId, maxTurnSteps, conversationKey, logger, ct);
        return Task.FromResult<string?>(null);
    }

    public static async Task TryAdvanceTurnWorkAsync(IBrain brain, INeuronContext context, string? workId, int completedStepCount, ILogger logger, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workId) || context.ClassOf("ai.orchestrator") is null) { return; }
        try
        {
            await brain.Get<IOrchestrator>(workId).UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: completedStepCount), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Optional IOrchestrator turn Advance skipped for {WorkId}.", workId);
        }
    }

    public static async Task TryFinishTurnWorkAsync(IBrain brain, INeuronContext context, string? workId, string terminalPhase, string? error, ILogger logger, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workId) || context.ClassOf("ai.orchestrator") is null) { return; }
        try
        {
            var orchestrator = brain.Get<IOrchestrator>(workId);
            _ = await (terminalPhase switch
            {
                "completed" => orchestrator.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Completed), ct),
                "cancelled" => orchestrator.Steer(new OrchestrationSteer(SteerAction.Cancel, Input: error ?? "Stopped by caller."), ct),
                _ => orchestrator.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Failed, Error: error ?? "Turn failed."), ct),
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Optional IOrchestrator turn completion ({Phase}) skipped for {WorkId}.", terminalPhase, workId);
        }
    }

    private static async Task<(Caller? CapturedCaller, string? Refusal)> ResolvePersonFromIdentityAsync(
        EdgeAuthority edge, IServiceProvider? scopedServices, BrainId brainId, string? originPersonAccount, string conversationKey, ILogger logger, CancellationToken turnCt)
    {
        var stampedAuthor = string.IsNullOrWhiteSpace(originPersonAccount) ? null : originPersonAccount.Trim();
        BrainOwnerStamp? ownerStamp = null;
        Exception? ownerStampFailure = null;
        var identityClient = scopedServices?.GetService<IIdentityClient>();
        if (identityClient is not null)
        {
            try
            {
                ownerStamp = await BrainOwners.ResolveOwnerStampAsync(identityClient, brainId, turnCt).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ownerStampFailure = ex;
            }
        }

        if (ownerStamp is not null && (stampedAuthor is null || string.Equals(stampedAuthor, ownerStamp.AccountId, StringComparison.Ordinal) || string.Equals(stampedAuthor, ownerStamp.PrincipalId, StringComparison.Ordinal) || string.Equals(stampedAuthor, brainId.Value, StringComparison.Ordinal)))
        {
            return (ownerStamp.ToPersonCaller(edge), null);
        }

        if (stampedAuthor is not null && identityClient is not null)
        {
            var account = await identityClient.ReadAccount(stampedAuthor).ConfigureAwait(false);
            var principal = !string.IsNullOrWhiteSpace(account?.OwnerPrincipalId) ? account.OwnerPrincipalId : stampedAuthor;
            var accountId = !string.IsNullOrWhiteSpace(account?.AccountId) ? account.AccountId : stampedAuthor;
            return (edge.Person(principal, accountId, brainId), null);
        }

        if (stampedAuthor is not null)
        {
            return (edge.Person(stampedAuthor, stampedAuthor, brainId), null);
        }

        var refusal = $"No person is behind this turn on brain '{brainId.Value}': the caller carries no kernel-stamped person and the brain directory resolved no owner.";
        logger.LogWarning(ownerStampFailure, "Refusing agent turn for {ConversationKey} on brain {BrainId}: {Refusal}", conversationKey, brainId.Value, refusal);
        return (null, refusal);
    }
}
