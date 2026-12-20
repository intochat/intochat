using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed class AgentTurnExecutionHost(
    IBrain brain,
    INeuronContext context,
    BrainId brainId,
    IServiceProvider? services,
    IModelInference? inference,
    ILogger logger,
    ILoggerFactory? loggerFactory,
    ConcurrentDictionary<string, CancellationTokenSource> activeTurns)
{
    private const int DefaultMaxModelCalls = 32;
    private readonly AgentTurnDispatcher _dispatcher = new(brain, context, inference, logger, loggerFactory);

    public async Task<AgentTurnOutcome> ExecuteTurnCoreAsync(AgentTurnRequest request, string conversationKey, CancellationToken ct)
    {
        if (await AgentTurnContextLoader.IsPosturePausedAsync(brain, context, brainId, logger).ConfigureAwait(false))
        {
            return new AgentTurnOutcome(false, Error: "Agent turns are paused by security.posture interrupt.");
        }

        if (string.IsNullOrWhiteSpace(request.UserMessage) && string.IsNullOrWhiteSpace(request.MessageId))
        {
            return new AgentTurnOutcome(false, Error: "UserMessage or an attachment is required.");
        }

        var defaultAgent = (services?.GetService<ConversationDefaults>() ?? ConversationDefaults.Generic).DefaultAgentId;
        var handle = string.IsNullOrWhiteSpace(request.AgentHandle) ? defaultAgent : request.AgentHandle.Trim().TrimStart('@');
        var conversation = brain.Get<IConversation>(conversationKey);
        var slice = await conversation.BeginTurnSlice(handle, request.MessageId, ct).ConfigureAwait(false);
        if (slice.AlreadyAnswered) { return new AgentTurnOutcome(true, ReplyMessageId: slice.Reply.EntryId.Value); }
        if (slice.Reply.Revision == slice.PriorRevision) { return new AgentTurnOutcome(false, ReplyMessageId: slice.Reply.EntryId.Value, Error: null); }

        if (string.IsNullOrWhiteSpace(request.UserMessage) && slice.CurrentSaid?.Attachments is not { Length: > 0 })
        {
            await conversation.FailReply(slice.Reply.ReplyId, "UserMessage or an attachment is required.", ct).ConfigureAwait(false);
            return new AgentTurnOutcome(false, ReplyMessageId: slice.Reply.EntryId.Value, Error: "UserMessage or an attachment is required.");
        }

        return await ExecutePreparedTurnAsync(request, conversationKey, conversation, handle, slice, ct).ConfigureAwait(false);
    }

    private async Task<AgentTurnOutcome> ExecutePreparedTurnAsync(
        AgentTurnRequest request, string conversationKey, IConversation conversation, string handle, TurnSlice slice, CancellationToken ct)
    {
        var isSharedRoom = slice.TrustPosture == ThreadTrustPosture.CrossBrainShared;
        var seated = ResolveSeatedAgent(slice.SeatedAgent, slice.Title, isSharedRoom);
        var resolvedModel = AgentTurnHelpers.ResolveTurnModel(request.ModelId, seated?.Model);
        var window = await BuildTranscriptWindowAsync(slice, resolvedModel, isSharedRoom, ct).ConfigureAwait(false);
        var recallQuery = ResolveRecallQuery(request, slice.CurrentSaid);
        var (ownerRulesBlock, fastPathHint) = await LoadGuidanceAsync(isSharedRoom, seated, recallQuery, ct).ConfigureAwait(false);
        var modality = ResolveModality(conversationKey, request.MessageId);
        var instructions = AgentTurnHelpers.BuildInstructions(
            handle, seated, ownerRulesBlock, await AgentTurnContextLoader.LoadCodebaseBlockAsync(brain, context, brainId, logger, ct).ConfigureAwait(false),
            modality, services?.GetService<IAiVoiceTurnPolicy>());
        var maxSteps = Math.Clamp(seated?.MaxModelCalls ?? DefaultMaxModelCalls, 1, 512);
        var turnWorkId = await AgentTurnContextLoader.TryBeginTurnWorkAsync(brain, context, isSharedRoom, handle, recallQuery, slice.Reply.ReplyId, maxSteps, conversationKey, logger, ct).ConfigureAwait(false);

        return await ExecuteActiveRunAsync(
            request, conversationKey, conversation, handle, slice, seated, resolvedModel, window, recallQuery,
            fastPathHint, instructions, maxSteps, turnWorkId, isSharedRoom, ct).ConfigureAwait(false);
    }

    private async Task<AgentTurnOutcome> ExecuteActiveRunAsync(
        AgentTurnRequest request, string conversationKey, IConversation conversation, string handle, TurnSlice slice,
        AgentDefinition? seated, ModelSelection? resolvedModel, ModelWindow window, string recallQuery,
        SystemOneHint? fastPathHint, string instructions, int maxSteps, string? turnWorkId, bool isSharedRoom, CancellationToken ct)
    {
        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        activeTurns[slice.Reply.ReplyId] = turnCts;
        var result = new TurnDispatchResult(null, resolvedModel?.Model, null, null, false);

        try
        {
            result = await RunDispatchScopedAsync(
                request, conversationKey, conversation, handle, slice, seated, resolvedModel, window, recallQuery,
                fastPathHint, instructions, maxSteps, turnWorkId, isSharedRoom, result.ActualModelId, turnCts.Token).ConfigureAwait(false);
            if (result.FailureError is "__CALLER_REFUSED__") { return new AgentTurnOutcome(false, ReplyMessageId: slice.Reply.EntryId.Value, Error: result.SingleTool); }
        }
        catch (OperationCanceledException) when (turnCts.IsCancellationRequested) { result = result with { CancelledByStop = true }; }
        catch (Exception ex) when (turnCts.IsCancellationRequested && !ct.IsCancellationRequested) { logger.LogDebug(ex, "AgentTurnEngineNeuron turn cancelled during teardown for {ConversationKey}.", conversationKey); result = result with { CancelledByStop = true }; }
        catch (Exception ex) when (ex is not OperationCanceledException) { result = result with { FailureError = AgentTurnHelpers.SanitizeTurnError(ex.Message) }; logger.LogWarning(ex, "AgentTurnEngineNeuron turn failed for {ConversationKey}.", conversationKey); }
        finally { activeTurns.TryRemove(slice.Reply.ReplyId, out _); }

        return await FinalizeTurnAsync(conversation, slice.Reply, turnWorkId, result.SingleTool, result.ActualModelId, result.FailureError, result.GiReceipt, result.CancelledByStop, isSharedRoom, ct).ConfigureAwait(false);
    }

    private async Task<TurnDispatchResult> RunDispatchScopedAsync(
        AgentTurnRequest request, string conversationKey, IConversation conversation, string handle, TurnSlice slice,
        AgentDefinition? seated, ModelSelection? resolvedModel, ModelWindow window, string recallQuery,
        SystemOneHint? fastPathHint, string instructions, int maxSteps, string? turnWorkId, bool isSharedRoom,
        string? actualModelId, CancellationToken turnCt)
    {
        using var serviceScope = services?.CreateScope();
        var scoped = serviceScope?.ServiceProvider ?? services;
        var edge = scoped?.GetService<EdgeAuthority>();
        var (capturedCaller, callerRefusal) = await AgentTurnContextLoader.ResolveCallerAsync(
            context, brainId, isSharedRoom, edge, scoped, request.OriginPersonAccount, slice.Reply.ReplyId, conversationKey, logger, turnCt).ConfigureAwait(false);
        if (callerRefusal is not null)
        {
            await conversation.FailReply(slice.Reply.ReplyId, callerRefusal, turnCt).ConfigureAwait(false);
            return new TurnDispatchResult(callerRefusal, actualModelId, "__CALLER_REFUSED__", null, false);
        }

        var inputMessage = BuildInputMessage(request, slice.CurrentSaid, isSharedRoom);
        var windowSummary = !string.IsNullOrWhiteSpace(slice.LatestSummary) ? slice.LatestSummary : window.Summary;
        var provider = CreateResonanceProvider(conversationKey, slice.Reply.ReplyId, recallQuery, slice.CurrentSaid, seated, scoped, edge, capturedCaller, isSharedRoom);
        var plan = BuildTurnPlan(conversationKey, handle, slice, seated, resolvedModel, window, windowSummary, inputMessage, instructions, maxSteps, fastPathHint, isSharedRoom);
        return await _dispatcher.DispatchAsync(
            request, conversationKey, conversation, handle, slice, seated, resolvedModel, window, windowSummary,
            inputMessage, instructions, maxSteps, turnWorkId, isSharedRoom, provider, scoped, edge, capturedCaller, actualModelId, plan, turnCt).ConfigureAwait(false);
    }

    private async Task<AgentTurnOutcome> FinalizeTurnAsync(
        IConversation conversation, ReplyHandle replyHandle, string? turnWorkId, string? singleTool,
        string? actualModelId, string? failureError, GiTurnReceipt? giReceipt, bool cancelledByStop, bool isSharedRoom, CancellationToken ct)
    {
        try { await conversation.SetTyping(isTyping: false, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "SetTyping(false) skipped for {ReplyId}.", replyHandle.ReplyId); }

        if (cancelledByStop)
        {
            await AgentTurnContextLoader.TryFinishTurnWorkAsync(brain, context, turnWorkId, "cancelled", error: null, logger, CancellationToken.None).ConfigureAwait(false);
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: null);
        }

        if (failureError is not null)
        {
            await AgentTurnContextLoader.TryFinishTurnWorkAsync(brain, context, turnWorkId, "failed", failureError, logger, CancellationToken.None).ConfigureAwait(false);
            await conversation.FailReply(replyHandle.ReplyId, failureError, ct).ConfigureAwait(false);
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: failureError);
        }

        await AgentTurnContextLoader.TryFinishTurnWorkAsync(brain, context, turnWorkId, "completed", error: null, logger, CancellationToken.None).ConfigureAwait(false);
        await AttachReceiptsAsync(conversation, replyHandle.ReplyId, giReceipt, isSharedRoom, ct).ConfigureAwait(false);
        await conversation.CompleteReply(replyHandle.ReplyId, cards: null, singleTool: singleTool, ct: ct, modelId: actualModelId).ConfigureAwait(false);
        return new AgentTurnOutcome(true, ReplyMessageId: replyHandle.EntryId.Value);
    }

    private async Task AttachReceiptsAsync(IConversation conversation, string replyId, GiTurnReceipt? giReceipt, bool isSharedRoom, CancellationToken ct)
    {
        if (giReceipt is null) { return; }
        await conversation.AttachGiReceipt(replyId, giReceipt, ct).ConfigureAwait(false);
        if (!isSharedRoom && context.ClassOf("codebase.session") is not null)
        {
            try { _ = await brain.Get<ICodebaseSession>(ICodebaseSession.Key(brainId)).AttachGiReceipt(giReceipt, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Optional codebase.session AttachGiReceipt skipped for {ReplyId}.", replyId); }
        }
    }

    private static AgentDefinition? ResolveSeatedAgent(AgentDefinition? seated, string? title, bool isSharedRoom)
    {
        if (!isSharedRoom) { return seated; }
        var confined = SharedRoomAgentPolicy.Confine(seated ?? SharedRoomAgentPolicy.CreateRoomAgent(title), title);
        SharedRoomAgentPolicy.AssertConfined(confined);
        return confined;
    }

    private async Task<ModelWindow> BuildTranscriptWindowAsync(TurnSlice slice, ModelSelection? resolvedModel, bool isSharedRoom, CancellationToken ct)
    {
        var activeSaids = slice.PostSummaryEntries.OfType<Said>().ToList();
        if (slice.CurrentSaid is not null && !activeSaids.Contains(slice.CurrentSaid)) { activeSaids.Add(slice.CurrentSaid); }
        Func<AttachmentRef, AiContent?> resolver = activeSaids.Count > 0
            ? await ModelContext.CreateStoreResolverAsync(brainId, activeSaids, services?.GetService<FileAttachmentStore>(), AgentTurnHelpers.DoesModelSupportVision(resolvedModel, services?.GetService<ModelCatalog>()), ct).ConfigureAwait(false)
            : static _ => null;
        return ModelContext.FromEntries(slice.PostSummaryEntries, resolver, forceSpeakerAttribution: isSharedRoom);
    }

    private async Task<(string OwnerRules, SystemOneHint? FastPath)> LoadGuidanceAsync(bool isSharedRoom, AgentDefinition? seated, string recallQuery, CancellationToken ct)
    {
        if (isSharedRoom) { return (string.Empty, null); }
        var seatedCount = seated?.Contexts?.Length ?? 0;
        var recallCtx = seated?.Contexts?.FirstOrDefault(c => c.EndsWith("memory.recall", StringComparison.Ordinal) && (!string.Equals(c, "context/memory.recall", StringComparison.Ordinal) || seatedCount <= 2));
        if (context.ClassOf("ai.resonance") is not null)
        {
            return (await AgentTurnMemoryLoader.LoadMemoryBlockAsync(brain, context, brainId, recallQuery, recallCtx, seated?.MemoryScopeKey, logger, ct).ConfigureAwait(false), null);
        }

        var memTask = AgentTurnMemoryLoader.LoadMemoryBlockAsync(brain, context, brainId, recallQuery, recallCtx, seated?.MemoryScopeKey, logger, ct);
        var fpTask = AgentTurnContextLoader.TryResolveSystemOneHintAsync(brain, context, services, recallQuery, logger);
        await Task.WhenAll(memTask, fpTask).ConfigureAwait(false);
        return (await memTask.ConfigureAwait(false), await fpTask.ConfigureAwait(false));
    }

    private AiResponseModality ResolveModality(string conversationKey, string? messageId)
        => (services?.GetService<IAiVoiceTurnPolicy>() ?? new DefaultAiVoiceTurnPolicy()).IsVoiceTurn(conversationKey, messageId) ? AiResponseModality.Voice : AiResponseModality.Text;

    private static string ResolveRecallQuery(AgentTurnRequest request, Said? currentSaid)
        => !string.IsNullOrWhiteSpace(request.UserMessage) ? request.UserMessage : currentSaid is not null ? ConversationSupport.SummarizePrompt(currentSaid.Text, currentSaid.Attachments) : string.Empty;

    private ResonanceContextProvider CreateResonanceProvider(string conversationKey, string replyId, string recallQuery, Said? currentSaid, AgentDefinition? seated, IServiceProvider? scoped, EdgeAuthority? edge, Caller? capturedCaller, bool isSharedRoom)
        => new(new ResonanceTurnContext(
            Brain: brainId, ReplyId: replyId, ConversationKey: conversationKey, RecallQuery: recallQuery,
            CurrentSaid: currentSaid, Seated: seated, ScopedServices: scoped, Edge: edge, CapturedCaller: capturedCaller,
            ResonanceField: !isSharedRoom && context.ClassOf("ai.resonance") is not null ? brain.Get<IResonanceField>(IResonanceField.DefaultKey) : null,
            DecisionGate: !isSharedRoom && context.ClassOf("ai.decision-gate") is not null ? brain.Get<IDecisionGate>(IDecisionGate.DefaultKey) : null,
            EntityPerception: !isSharedRoom && context.ClassOf("ai.perception") is not null ? brain.Get<IEntityPerception>(IEntityPerception.DefaultKey) : null,
            DocumentationEntity: !isSharedRoom && context.ClassOf("ai.entity.docs") is not null ? brain.Get<IDocumentationEntity>(IDocumentationEntity.DefaultKey) : null,
            IsSharedRoom: isSharedRoom));

    private TurnPlan BuildTurnPlan(string conversationKey, string handle, TurnSlice slice, AgentDefinition? seated, ModelSelection? resolvedModel, ModelWindow window, string? windowSummary, AiMessage inputMessage, string instructions, int maxSteps, SystemOneHint? fastPathHint, bool isSharedRoom)
    {
        var baseline = UniversalAgentCapabilities.InoContexts;
        var contexts = isSharedRoom ? [] : seated?.Contexts is { Length: > 0 } sc ? [.. sc.Concat(baseline).Select(c => AgentTurnHelpers.NormalizeContextKey(c, brainId.Value)).Distinct(StringComparer.Ordinal)] : baseline;
        EntryId? anchor = slice.PostSummaryEntries.Length >= 4 ? slice.PostSummaryEntries[^Math.Min(2, slice.PostSummaryEntries.Length)].Id : null;
        return new TurnPlan(brainId.Value, conversationKey, slice.Reply.ReplyId, window.Messages, windowSummary, inputMessage, instructions, contexts, resolvedModel, null, maxSteps, true)
        {
            AgentName = handle, TrustPosture = slice.TrustPosture, IncludeComponentOperations = !isSharedRoom && (seated?.IncludeComponentOperations ?? true),
            ToolSources = isSharedRoom ? null : seated?.ToolSources, MemoryScopeKey = isSharedRoom ? null : (seated?.MemoryScopeKey ?? $"memory/bots/{handle.ToLowerInvariant()}"),
            FastPath = fastPathHint, OnCompactionSummary = anchor is { } aid ? (s, token) => brain.Get<IConversation>(conversationKey).AppendCompactionCheckpoint(handle, aid, s, token) : null,
        };
    }

    private static AiMessage BuildInputMessage(AgentTurnRequest request, Said? currentSaid, bool isSharedRoom)
    {
        var sender = isSharedRoom && !string.IsNullOrWhiteSpace(request.OriginPersonAccount) ? new SenderIdentity(request.OriginPersonAccount.Trim(), request.OriginPersonAccount.Trim(), SenderKind.Human) : null;
        var text = isSharedRoom && sender is not null ? AgentTurnHelpers.FrameRoomSpeakerText(sender, request.UserMessage) : request.UserMessage;
        return new AiMessage("user", currentSaid is not null ? ModelContext.ProjectSaidContent(currentSaid with { Text = text }, static _ => null) : [new AiText(text)]) { Sender = sender };
    }
}
