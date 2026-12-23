using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Chat;
using IntoChat.Modules.AI.Attachments;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.AI.Inference;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance.Application;
using IntoChat.Neurons;
using IntoChat.UI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Agents;

internal sealed class TurnExecutionPipeline(
    IBrain brain,
    INeuronContext context,
    BrainId brainId,
    IServiceProvider? services,
    IModelInference? inference,
    ILogger logger,
    ILoggerFactory? loggerFactory,
    ConcurrentDictionary<string, CancellationTokenSource> activeTurns)
{
    private const int DefaultMaxModelCalls = 64;

    public async Task<AgentTurnOutcome> ExecuteTurnCoreAsync(
        AgentTurnRequest request,
        string conversationKey,
        NeuronId threadNeuronId,
        CancellationToken ct)
    {
        if (await AgentTurnContextLoader.IsPosturePausedAsync(brain, context, brainId, logger).ConfigureAwait(false))
        {
            return new AgentTurnOutcome(false, Error: "Agent turns are paused by security.posture interrupt.");
        }

        if (string.IsNullOrWhiteSpace(request.UserMessage) && string.IsNullOrWhiteSpace(request.MessageId))
        {
            return new AgentTurnOutcome(false, Error: "UserMessage or an attachment is required.");
        }

        var handle = string.IsNullOrWhiteSpace(request.AgentHandle) ? ChatDefaults.DefaultAgentId : request.AgentHandle.Trim().TrimStart('@');
        var sliceReply = await ChatRuntimeDispatcher.AskNeuronAsync<TurnSliceInternal>(
            services, threadNeuronId, new BeginTurnSliceInternal(handle, request.MessageId), ct).ConfigureAwait(false);
        var slice = sliceReply.Slice;
        if (slice.AlreadyAnswered) { return new AgentTurnOutcome(true, ReplyMessageId: slice.Reply.EntryId.Value); }
        if (slice.Reply.Revision == slice.PriorRevision) { return new AgentTurnOutcome(false, ReplyMessageId: slice.Reply.EntryId.Value, Error: null); }

        if (string.IsNullOrWhiteSpace(request.UserMessage) && slice.CurrentSaid?.Attachments is not { Length: > 0 })
        {
            await ChatRuntimeDispatcher.DispatchAsync(
                services, threadNeuronId, new FailChatReply(conversationKey, slice.Reply.ReplyId, "UserMessage or an attachment is required."), ct).ConfigureAwait(false);
            return new AgentTurnOutcome(false, ReplyMessageId: slice.Reply.EntryId.Value, Error: "UserMessage or an attachment is required.");
        }

        return await ExecutePreparedTurnAsync(request, conversationKey, threadNeuronId, handle, slice, ct).ConfigureAwait(false);
    }

    private async Task<AgentTurnOutcome> ExecutePreparedTurnAsync(
        AgentTurnRequest request, string conversationKey, NeuronId threadNeuronId, string handle, TurnSlice slice, CancellationToken ct)
    {
        var isSharedRoom = slice.TrustPosture == ThreadTrustPosture.CrossBrainShared;
        var seated = ResolveSeatedAgent(slice.SeatedAgent, slice.Title, isSharedRoom);
        var resolvedModel = AgentTurnHelpers.ResolveTurnModel(request.ModelId, seated?.Model);
        var window = await BuildTranscriptWindowAsync(slice, resolvedModel, isSharedRoom, ct).ConfigureAwait(false);
        var recallQuery = ResolveRecallQuery(request, slice.CurrentSaid);
        var (ownerRulesBlock, fastPathHint) = await LoadGuidanceAsync(isSharedRoom, seated, recallQuery, ct).ConfigureAwait(false);
        var modality = ResolveModality(conversationKey, request.MessageId);
        var codebaseBlock = await AgentTurnContextLoader.LoadCodebaseBlockAsync(brain, context, brainId, logger, ct).ConfigureAwait(false);
        var radarBlock = isSharedRoom ? string.Empty : await AgentTurnContextLoader.LoadOrchestrationsRadarAsync(brain, context, logger, ct).ConfigureAwait(false);
        var instructions = AgentTurnHelpers.BuildInstructions(
            handle, seated, ownerRulesBlock, codebaseBlock,
            modality, services?.GetService<IAiVoiceTurnPolicy>(), radarBlock);
        var maxSteps = Math.Clamp(seated?.MaxModelCalls ?? DefaultMaxModelCalls, 1, 512);

        return await ExecuteActiveRunAsync(
            request, conversationKey, threadNeuronId, handle, slice, seated, resolvedModel, window, recallQuery,
            fastPathHint, instructions, maxSteps, turnWorkId: null, isSharedRoom, ct).ConfigureAwait(false);
    }

    private async Task<AgentTurnOutcome> ExecuteActiveRunAsync(
        AgentTurnRequest request, string conversationKey, NeuronId threadNeuronId, string handle, TurnSlice slice,
        AgentDefinition? seated, ModelSelection? resolvedModel, ModelWindow window, string recallQuery,
        SystemOneHint? fastPathHint, string instructions, int maxSteps, string? turnWorkId, bool isSharedRoom, CancellationToken ct)
    {
        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        activeTurns[slice.Reply.ReplyId] = turnCts;
        var result = new TurnDispatchResult(null, resolvedModel?.Model, null, null, false);

        try
        {
            result = await RunDispatchScopedAsync(
                request, conversationKey, threadNeuronId, handle, slice, seated, resolvedModel, window, recallQuery,
                fastPathHint, instructions, maxSteps, turnWorkId, isSharedRoom, result.ActualModelId, turnCts.Token).ConfigureAwait(false);
            if (result.FailureError is "__CALLER_REFUSED__") { return new AgentTurnOutcome(false, ReplyMessageId: slice.Reply.EntryId.Value, Error: result.SingleTool); }
        }
        catch (OperationCanceledException) when (turnCts.IsCancellationRequested) { result = result with { CancelledByStop = true }; }
        catch (Exception ex) when (turnCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Turn cancelled during teardown for {ConversationKey}.", conversationKey);
            result = result with { CancelledByStop = true };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            result = result with { FailureError = AgentTurnHelpers.SanitizeTurnError(ex.Message) };
            logger.LogWarning(ex, "Turn failed for {ConversationKey}.", conversationKey);
        }
        finally
        {
            activeTurns.TryRemove(slice.Reply.ReplyId, out _);
            await TurnCommitter.ResetTypingSafeAsync(services, threadNeuronId, conversationKey, slice.Reply.ReplyId, logger).ConfigureAwait(false);
        }

        return await TurnCommitter.CommitTurnAsync(services, brain, context, brainId, threadNeuronId, conversationKey, slice.Reply, turnWorkId, result, isSharedRoom, logger, ct).ConfigureAwait(false);
    }

    private async Task<TurnDispatchResult> RunDispatchScopedAsync(
        AgentTurnRequest request, string conversationKey, NeuronId threadNeuronId, string handle, TurnSlice slice,
        AgentDefinition? seated, ModelSelection? resolvedModel, ModelWindow window, string recallQuery,
        SystemOneHint? fastPathHint, string instructions, int maxSteps, string? turnWorkId, bool isSharedRoom,
        string? actualModelId, CancellationToken turnCt)
    {
        using var serviceScope = services?.CreateScope();
        var scoped = serviceScope?.ServiceProvider ?? services;
        var edge = scoped?.GetService<CallerAuthority>();
        var (capturedCaller, callerRefusal) = await AgentTurnContextLoader.ResolveCallerAsync(
            context, brainId, isSharedRoom, edge, scoped, request.OriginPersonAccount, slice.Reply.ReplyId, conversationKey, logger, turnCt).ConfigureAwait(false);
        if (callerRefusal is not null)
        {
            await ChatRuntimeDispatcher.DispatchAsync(services, threadNeuronId, new FailChatReply(conversationKey, slice.Reply.ReplyId, callerRefusal), turnCt).ConfigureAwait(false);
            return new TurnDispatchResult(callerRefusal, actualModelId, "__CALLER_REFUSED__", null, false);
        }

        var inputMessage = BuildInputMessage(request, slice.CurrentSaid, isSharedRoom);
        var windowSummary = !string.IsNullOrWhiteSpace(slice.LatestSummary) ? slice.LatestSummary : window.Summary;
        var provider = CreateResonanceProvider(conversationKey, slice.Reply.ReplyId, recallQuery, slice.CurrentSaid, seated, scoped, edge, capturedCaller, isSharedRoom);
        var sink = new ConversationTurnSink(services, brain, context, threadNeuronId, conversationKey, slice.Reply.ReplyId, turnWorkId, provider, actualModelId, logger);
        var canRunLoop = scoped?.GetService<ModelCatalog>() is not null && (scoped?.GetService<IChatClient>() is not null || (inference ?? scoped?.GetService<IModelInference>()) is not null || scoped?.GetService<ICredentialResolver>() is not null);
        if (!canRunLoop)
        {
            using var llmAdapter = new LlmContractChatClient(brain.Get<ILLM>(), resolvedModel);
            using var fastPathClient = new SystemOneFastPathChatClient(
                llmAdapter, provider, scoped, edge, capturedCaller, conversationKey, slice.Reply.ReplyId, seated,
                onEventAsync: (ev, evCt) => sink.EmitAsync(ev, evCt).AsTask());
            var history = new List<ChatMessage>(window.Messages.Length + 1);
            if (!string.IsNullOrWhiteSpace(windowSummary)) { history.Add(new(ChatRole.System, "Earlier conversation summary:\n" + windowSummary.Trim())); }
            history.AddRange(window.Messages.Select(InferenceMapping.ToChatMessage));
            var fallbackAgent = new Microsoft.Agents.AI.ChatClientAgent(fastPathClient, new Microsoft.Agents.AI.ChatClientAgentOptions
            {
                Name = handle,
                UseProvidedChatClientAsIs = true,
                ChatOptions = new ChatOptions { Instructions = instructions, ModelId = resolvedModel?.Model },
                ChatHistoryProvider = new ConversationGrainHistoryProvider(history),
                AIContextProviders = [provider],
            }, loggerFactory);
            using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
            {
                var session = await fallbackAgent.CreateSessionAsync(turnCt).ConfigureAwait(false);
                await foreach (var update in fallbackAgent.RunStreamingAsync([InferenceMapping.ToChatMessage(inputMessage)], session, cancellationToken: turnCt).ConfigureAwait(false))
                {
                    if (!string.IsNullOrEmpty(update.Text)) { await sink.EmitAsync(new AgentTurnEvent.TextChunk(update.Text), turnCt).ConfigureAwait(false); }
                }
            }
            return await sink.CompleteAsync(turnCt).ConfigureAwait(false);
        }

        var plan = BuildTurnPlan(conversationKey, threadNeuronId, handle, slice, seated, resolvedModel, window, windowSummary, inputMessage, instructions, maxSteps, fastPathHint, isSharedRoom);
        var loop = new AgentTurnLoop(scoped!, logger: loggerFactory?.CreateLogger<AgentTurnLoop>(), loggerFactory: loggerFactory);
        using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
        {
            await loop.ExecuteAsync(plan, sink, provider, turnCt).ConfigureAwait(false);
        }

        return await sink.CompleteAsync(turnCt).ConfigureAwait(false);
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

    private ResonanceContextProvider CreateResonanceProvider(
        string conversationKey, string replyId, string recallQuery, Said? currentSaid, AgentDefinition? seated,
        IServiceProvider? scoped, CallerAuthority? edge, Caller? capturedCaller, bool isSharedRoom)
        => new(new ResonanceTurnContext(
            Brain: brainId, ReplyId: replyId, ConversationKey: conversationKey, RecallQuery: recallQuery,
            CurrentSaid: currentSaid, Seated: seated, ScopedServices: scoped, Edge: edge, CapturedCaller: capturedCaller,
            ResonanceField: !isSharedRoom && context.ClassOf("ai.resonance") is not null ? brain.Get<Resonance.IResonanceField>(Resonance.IResonanceField.DefaultKey) : null,
            DecisionGate: !isSharedRoom && context.ClassOf("ai.decision-gate") is not null ? brain.Get<IDecisionGate>(IDecisionGate.DefaultKey) : null,
            IsSharedRoom: isSharedRoom));

    private TurnPlan BuildTurnPlan(
        string conversationKey, NeuronId threadNeuronId, string handle, TurnSlice slice, AgentDefinition? seated,
        ModelSelection? resolvedModel, ModelWindow window, string? windowSummary, AiMessage inputMessage,
        string instructions, int maxSteps, SystemOneHint? fastPathHint, bool isSharedRoom)
    {
        var baseline = UniversalAgentCapabilities.InoContexts;
        var contexts = isSharedRoom ? [] : seated?.Contexts is { Length: > 0 } sc ? [.. sc.Concat(baseline).Select(c => AgentTurnHelpers.NormalizeContextKey(c, brainId.Value)).Distinct(StringComparer.Ordinal)] : baseline;
        return new TurnPlan(brainId.Value, conversationKey, slice.Reply.ReplyId, window.Messages, windowSummary, inputMessage, instructions, contexts, resolvedModel, null, maxSteps, true)
        {
            AgentName = handle,
            TrustPosture = slice.TrustPosture,
            IncludeComponentOperations = !isSharedRoom && (seated?.IncludeComponentOperations ?? true),
            ToolSources = isSharedRoom ? null : seated?.ToolSources,
            MemoryScopeKey = isSharedRoom ? null : (seated?.MemoryScopeKey ?? $"memory/bots/{handle.ToLowerInvariant()}"),
            FastPath = fastPathHint,
            TranscriptSources = window.Sources,
            OnCompactionCheckpoint = (summary, excludedUpTo, token) =>
                excludedUpTo is { } aid && !string.IsNullOrWhiteSpace(aid.Value) && services is not null
                    ? ChatRuntimeDispatcher.DispatchAsync(services, threadNeuronId, new AppendCompactionInternal(handle, aid, summary), token)
                    : Task.CompletedTask,
        };
    }

    private static AiMessage BuildInputMessage(AgentTurnRequest request, Said? currentSaid, bool isSharedRoom)
    {
        var sender = isSharedRoom && !string.IsNullOrWhiteSpace(request.OriginPersonAccount) ? new SenderIdentity(request.OriginPersonAccount.Trim(), request.OriginPersonAccount.Trim(), SenderKind.Human) : null;
        var text = isSharedRoom && sender is not null ? AgentTurnHelpers.FrameRoomSpeakerText(sender, request.UserMessage) : request.UserMessage;
        return new AiMessage("user", currentSaid is not null ? ModelContext.ProjectSaidContent(currentSaid with { Text = text }, static _ => null) : [new AiText(text)]) { Sender = sender };
    }
}
