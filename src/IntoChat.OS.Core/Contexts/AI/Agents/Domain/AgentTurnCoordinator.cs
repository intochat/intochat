using System.Collections.Concurrent;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Apps.Agents;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI;

internal sealed class AgentTurnCoordinator(
    DigitalBrain.IBrain brain,
    INeuronContext context,
    BrainId brainId,
    IServiceProvider? services,
    IModelInference? inference,
    ILogger logger,
    ILoggerFactory? loggerFactory,
    ConcurrentDictionary<string, CancellationTokenSource> activeTurns)
{
    private const int DefaultMaxModelCalls = 32;

    public async Task<AgentTurnOutcome> ExecuteTurnCoreAsync(
        AgentTurnRequest request,
        string conversationKey,
        CancellationToken ct)
    {
        // Kernel-enforced security.posture gate: no Cortex script may bypass owner pause.
        if (context.ClassOf("agent-context") is not null)
        {
            try
            {
                var postureId = ConversationSupport.NormalizeContextNeuronId(brainId, SecurityPosture.Key);
                var posture = await brain.Get<IAgentContext>(postureId).Read().ConfigureAwait(true);
                if (posture.Entries.Any(static e =>
                    e.EffectiveTags.Contains(ContextTags.Interrupt, StringComparer.Ordinal)
                    && e.Provenance is { Trust: ContextTrust.User or ContextTrust.Platform }))
                {
                    return new AgentTurnOutcome(false, Error: "Agent turns are paused by security.posture interrupt.");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "ai.turn-engine posture check skipped.");
            }
        }

        var defaultAgent = (services?.GetService<ConversationDefaults>() ?? ConversationDefaults.Generic).DefaultAgentId;
        var handle = string.IsNullOrWhiteSpace(request.AgentHandle) ? defaultAgent : request.AgentHandle.Trim().TrimStart('@');
        var conversation = brain.Get<IConversation>(conversationKey);

        if (string.IsNullOrWhiteSpace(request.UserMessage) && string.IsNullOrWhiteSpace(request.MessageId))
        {
            return new AgentTurnOutcome(false, Error: "UserMessage or an attachment is required.");
        }

        var slice = await conversation.BeginTurnSlice(handle, request.MessageId, ct).ConfigureAwait(true);
        if (slice.AlreadyAnswered)
        {
            return new AgentTurnOutcome(true, ReplyMessageId: slice.Reply.EntryId.Value);
        }

        if (slice.Reply.Revision == slice.PriorRevision)
        {
            return new AgentTurnOutcome(false, ReplyMessageId: slice.Reply.EntryId.Value, Error: null);
        }

        var replyHandle = slice.Reply;
        var currentSaid = slice.CurrentSaid;
        if (string.IsNullOrWhiteSpace(request.UserMessage) && currentSaid?.Attachments is not { Length: > 0 })
        {
            await conversation.FailReply(replyHandle.ReplyId, "UserMessage or an attachment is required.", ct).ConfigureAwait(true);
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: "UserMessage or an attachment is required.");
        }

        var seated = slice.SeatedAgent;
        var isSharedRoom = slice.TrustPosture == ThreadTrustPosture.CrossBrainShared;
        if (isSharedRoom)
        {
            seated = SharedRoomAgentPolicy.Confine(
                seated ?? SharedRoomAgentPolicy.CreateRoomAgent(slice.Title),
                slice.Title);
            SharedRoomAgentPolicy.AssertConfined(seated);
        }

        var baselineContexts = UniversalAgentCapabilities.InoContexts;
        var contexts = isSharedRoom
            ? []
            : seated?.Contexts is { Length: > 0 } seatedContexts
                ? [.. seatedContexts.Concat(baselineContexts).Select(c => AgentTurnHelpers.NormalizeContextKey(c, brainId.Value)).Distinct(StringComparer.Ordinal)]
                : baselineContexts;
        var resolvedModel = AgentTurnHelpers.ResolveTurnModel(request.ModelId, seated?.Model);
        var attachmentStore = services?.GetService<FileAttachmentStore>();
        var supportsVision = AgentTurnHelpers.DoesModelSupportVision(resolvedModel, services?.GetService<ModelCatalog>());

        var postSummaryEntries = slice.PostSummaryEntries;
        var activeSaids = postSummaryEntries.OfType<Said>().ToList();
        if (currentSaid is not null && !activeSaids.Contains(currentSaid))
        {
            activeSaids.Add(currentSaid);
        }

        Func<AttachmentRef, AiContent?> attachmentResolver = static _ => null;
        if (activeSaids.Count > 0)
        {
            attachmentResolver = await ModelContext.CreateStoreResolverAsync(
                brainId,
                activeSaids,
                attachmentStore,
                supportsVision,
                ct).ConfigureAwait(true);
        }

        var window = ModelContext.FromEntries(postSummaryEntries, attachmentResolver, forceSpeakerAttribution: isSharedRoom);
        var transcript = window.Messages;
        var windowSummary = !string.IsNullOrWhiteSpace(slice.LatestSummary) ? slice.LatestSummary : window.Summary;

        var ownerRulesBlock = string.Empty;
        SystemOneHint? fastPathHint = null;
        var hasResonanceField = !isSharedRoom && context.ClassOf("ai.resonance") is not null;
        var recallQuery = !string.IsNullOrWhiteSpace(request.UserMessage)
            ? request.UserMessage
            : (currentSaid is not null ? ConversationSupport.SummarizePrompt(currentSaid.Text, currentSaid.Attachments) : string.Empty);
        if (!isSharedRoom)
        {
            var seatedCtxCount = seated?.Contexts?.Length ?? 0;
            var explicitRecallCtx = seated?.Contexts?.FirstOrDefault(c =>
                c.EndsWith("memory.recall", StringComparison.Ordinal)
                && (!string.Equals(c, "context/memory.recall", StringComparison.Ordinal) || seatedCtxCount <= 2));
            if (hasResonanceField)
            {
                ownerRulesBlock = await LoadMemoryBlockAsync(recallQuery, explicitRecallCtx, seated?.MemoryScopeKey, ct).ConfigureAwait(true);
            }
            else
            {
                var memoryTask = LoadMemoryBlockAsync(recallQuery, explicitRecallCtx, seated?.MemoryScopeKey, ct);
                var fastPathTask = TryResolveSystemOneHintAsync(recallQuery);
                await Task.WhenAll(memoryTask, fastPathTask).ConfigureAwait(true);
                ownerRulesBlock = await memoryTask.ConfigureAwait(true);
                fastPathHint = await fastPathTask.ConfigureAwait(true);
            }
        }

        var modality = VoiceSpeechSanitizer.IsVoiceTurn(conversationKey, request.MessageId)
            ? ResponseModality.Voice
            : ResponseModality.Text;
        var instructions = AgentTurnHelpers.BuildInstructions(handle, seated, ownerRulesBlock, await LoadCodebaseBlockAsync(ct).ConfigureAwait(true), modality);
        var maxTurnSteps = Math.Clamp(seated?.MaxModelCalls ?? DefaultMaxModelCalls, 1, 512);
        var turnWorkId = await TryBeginTurnWorkAsync(isSharedRoom, handle, recallQuery, replyHandle.ReplyId, maxTurnSteps, conversationKey, ct).ConfigureAwait(true);

        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        activeTurns[replyHandle.ReplyId] = turnCts;
        var turnCt = turnCts.Token;
        string? singleTool = null;
        string? actualModelId = resolvedModel?.Model;
        string? failureError = null;
        GiTurnReceipt? giReceipt = null;
        var cancelledByStop = false;

        try
        {
            using var serviceScope = services?.CreateScope();
            var scopedServices = serviceScope?.ServiceProvider ?? services;
            var modelInference = inference ?? scopedServices?.GetService<IModelInference>();
            var hasCatalog = scopedServices?.GetService<ModelCatalog>() is not null;
            var canRunTurnLoop = hasCatalog
                && (scopedServices?.GetService<IChatClient>() is not null
                    || modelInference is not null
                    || scopedServices?.GetService<IAiCredentials>() is not null);

            var edge = scopedServices?.GetService<EdgeAuthority>();
            var (capturedCaller, callerRefusal) = await ResolveCallerAsync(isSharedRoom, edge, scopedServices, request.OriginPersonAccount, replyHandle.ReplyId, conversationKey, turnCt).ConfigureAwait(true);
            if (callerRefusal is not null)
            {
                await conversation.FailReply(replyHandle.ReplyId, callerRefusal, turnCt).ConfigureAwait(true);
                return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: callerRefusal);
            }

            var inputSender = isSharedRoom && !string.IsNullOrWhiteSpace(request.OriginPersonAccount)
                ? new SenderIdentity(request.OriginPersonAccount.Trim(), request.OriginPersonAccount.Trim(), SenderKind.Human)
                : null;
            var inputText = isSharedRoom && inputSender is not null
                ? AgentTurnHelpers.FrameRoomSpeakerText(inputSender, request.UserMessage)
                : request.UserMessage;
            var inputContents = currentSaid is not null
                ? ModelContext.ProjectSaidContent(currentSaid with { Text = inputText }, attachmentResolver)
                : [new AiText(inputText)];
            var inputMessage = new AiMessage("user", inputContents) { Sender = inputSender };

            EntryId? checkpointAnchor = postSummaryEntries.Length >= 4
                ? postSummaryEntries[^Math.Min(2, postSummaryEntries.Length)].Id
                : null;
            Func<string, CancellationToken, Task>? onCompactionSummary = checkpointAnchor is { } anchorId
                ? (summaryText, persistCt) => conversation.AppendCompactionCheckpoint(handle, anchorId, summaryText, persistCt)
                : null;

            var resonanceProvider = new IntoChat.OS.Modules.AI.Resonance.Application.ResonanceContextProvider(
                new IntoChat.OS.Modules.AI.Resonance.Application.ResonanceTurnContext(
                    Brain: brainId,
                    ReplyId: replyHandle.ReplyId,
                    ConversationKey: conversationKey,
                    RecallQuery: recallQuery,
                    CurrentSaid: currentSaid,
                    Seated: seated,
                    ScopedServices: scopedServices,
                    Edge: edge,
                    CapturedCaller: capturedCaller,
                    ResonanceField: hasResonanceField ? brain.Get<IResonanceField>(IResonanceField.DefaultKey) : null,
                    DecisionGate: !isSharedRoom && context.ClassOf("ai.decision-gate") is not null ? brain.Get<IDecisionGate>(IDecisionGate.DefaultKey) : null,
                    EntityPerception: !isSharedRoom && context.ClassOf("ai.perception") is not null ? brain.Get<IEntityPerception>(IEntityPerception.DefaultKey) : null,
                    DocumentationEntity: !isSharedRoom && context.ClassOf("ai.entity.docs") is not null ? brain.Get<IDocumentationEntity>(IDocumentationEntity.DefaultKey) : null,
                    IsSharedRoom: isSharedRoom));

            if (canRunTurnLoop)
            {
                var plan = new TurnPlan(
                    ScopeId: brainId.Value,
                    Conversation: conversationKey,
                    RunId: replyHandle.ReplyId,
                    Transcript: transcript,
                    Summary: windowSummary,
                    Input: inputMessage,
                    Instructions: instructions,
                    Contexts: contexts,
                    Model: resolvedModel,
                    Options: null,
                    MaxModelCalls: maxTurnSteps,
                    Streaming: true)
                {
                    AgentName = handle,
                    TrustPosture = slice.TrustPosture,
                    IncludeComponentOperations = !isSharedRoom && (seated?.IncludeComponentOperations ?? true),
                    ToolSources = isSharedRoom ? null : seated?.ToolSources,
                    MemoryScopeKey = isSharedRoom ? null : (seated?.MemoryScopeKey ?? $"memory/bots/{handle.ToLowerInvariant()}"),
                    FastPath = fastPathHint,
                    OnCompactionSummary = onCompactionSummary,
                };

                (singleTool, actualModelId, failureError, giReceipt, cancelledByStop) = await RunTurnLoopAsync(
                    plan, scopedServices!, conversation, replyHandle.ReplyId, turnWorkId, edge, capturedCaller, resonanceProvider, actualModelId, turnCt).ConfigureAwait(true);
            }
            else
            {
                (singleTool, actualModelId, giReceipt) = await RunFallbackLlmAgentAsync(
                    handle, resolvedModel, instructions, transcript, windowSummary, inputMessage,
                    conversation, replyHandle.ReplyId, seated, scopedServices, edge, capturedCaller,
                    conversationKey, resonanceProvider, actualModelId, turnCt).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException) when (turnCts.IsCancellationRequested)
        {
            logger.LogDebug("AgentTurnEngineNeuron turn cancelled for {ConversationKey}.", conversationKey);
            cancelledByStop = true;
        }
        catch (Exception ex) when (turnCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "AgentTurnEngineNeuron turn cancelled during teardown for {ConversationKey}.", conversationKey);
            cancelledByStop = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failureError = AgentTurnHelpers.SanitizeTurnError(ex.Message);
            logger.LogWarning(ex, "AgentTurnEngineNeuron turn failed for {ConversationKey}.", conversationKey);
        }
        finally
        {
            activeTurns.TryRemove(replyHandle.ReplyId, out _);
        }

        if (cancelledByStop)
        {
            await TryFinishTurnWorkAsync(turnWorkId, "cancelled", error: null, CancellationToken.None).ConfigureAwait(true);
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: null);
        }

        if (failureError is not null)
        {
            await TryFinishTurnWorkAsync(turnWorkId, "failed", failureError, CancellationToken.None).ConfigureAwait(true);
            await conversation.FailReply(replyHandle.ReplyId, failureError, ct).ConfigureAwait(true);
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: failureError);
        }

        await TryFinishTurnWorkAsync(turnWorkId, "completed", error: null, CancellationToken.None).ConfigureAwait(true);
        if (giReceipt is not null)
        {
            await conversation.AttachGiReceipt(replyHandle.ReplyId, giReceipt, ct).ConfigureAwait(true);
            if (!isSharedRoom && context.ClassOf("codebase.session") is not null)
            {
                try
                {
                    _ = await brain.Get<IntoChat.OS.Modules.Apps.Session.ICodebaseSession>(
                        IntoChat.OS.Modules.Apps.Session.ICodebaseSession.Key(brainId))
                        .AttachGiReceipt(giReceipt, ct)
                        .ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug(ex, "Optional codebase.session AttachGiReceipt skipped for {ReplyId}.", replyHandle.ReplyId);
                }
            }
        }

        await conversation.CompleteReply(replyHandle.ReplyId, cards: null, singleTool: singleTool, ct: ct, modelId: actualModelId).ConfigureAwait(true);
        return new AgentTurnOutcome(true, ReplyMessageId: replyHandle.EntryId.Value);
    }

    private async Task<(string? SingleTool, string? ActualModelId, string? FailureError, GiTurnReceipt? GiReceipt, bool CancelledByStop)> RunTurnLoopAsync(
        TurnPlan plan,
        IServiceProvider scopedServices,
        IConversation conversation,
        string replyId,
        string? turnWorkId,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        IntoChat.OS.Modules.AI.Resonance.Application.ResonanceContextProvider resonanceProvider,
        string? actualModelId,
        CancellationToken turnCt)
    {
        var loop = new AgentTurnLoop(scopedServices, logger: loggerFactory?.CreateLogger<AgentTurnLoop>(), loggerFactory: loggerFactory);
        var completedTools = new List<string>();
        var deltaBuffer = new StringBuilder();
        string? failureError = null;
        GiTurnReceipt? giReceipt = null;
        var cancelledByStop = false;

        async Task FlushDeltasAsync()
        {
            if (deltaBuffer.Length == 0) { return; }
            var batch = deltaBuffer.ToString();
            deltaBuffer.Clear();
            await conversation.StreamDelta(replyId, batch, turnCt).ConfigureAwait(true);
        }

        using var initialGiScope = IntoChat.OS.Modules.AI.Resonance.Application.ResonanceTurnPipeline.EnterProvider(resonanceProvider);
        await using var enumerator = loop.Run(plan, turnCt).GetAsyncEnumerator(turnCt);
        while (true)
        {
            bool moved;
            using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
            using (IntoChat.OS.Modules.AI.Resonance.Application.ResonanceTurnPipeline.EnterProvider(resonanceProvider))
            {
                moved = await enumerator.MoveNextAsync().ConfigureAwait(true);
            }
            if (!moved) { break; }

            switch (enumerator.Current)
            {
                case AgentTurnEvent.ModelSelected selected when !string.IsNullOrWhiteSpace(selected.Model.Model):
                    actualModelId = selected.Model.Model;
                    break;
                case AgentTurnEvent.TextChunk { Content.Length: > 0 } chunk:
                    deltaBuffer.Append(chunk.Content);
                    if (deltaBuffer.Length >= 48 || chunk.Content.IndexOfAny([' ', '\n', '.', '!', '?']) >= 0)
                    {
                        await FlushDeltasAsync().ConfigureAwait(true);
                    }
                    break;
                case AgentTurnEvent.ToolStarted toolStarted:
                    await FlushDeltasAsync().ConfigureAwait(true);
                    await conversation.RecordToolCall(replyId, toolStarted.CallId, toolStarted.Name, toolStarted.Arguments, turnCt).ConfigureAwait(true);
                    break;
                case AgentTurnEvent.ToolCompleted toolCompleted:
                    await FlushDeltasAsync().ConfigureAwait(true);
                    completedTools.Add(toolCompleted.Name);
                    await conversation.RecordToolResult(replyId, toolCompleted.CallId, toolCompleted.Name, toolCompleted.Result, ok: true, turnCt).ConfigureAwait(true);
                    await TryAdvanceTurnWorkAsync(turnWorkId, completedTools.Count, turnCt).ConfigureAwait(true);
                    break;
                case AgentTurnEvent.ToolFailed toolFailed:
                    await FlushDeltasAsync().ConfigureAwait(true);
                    await conversation.RecordToolResult(replyId, toolFailed.CallId, toolFailed.Name, toolFailed.Message, ok: false, turnCt).ConfigureAwait(true);
                    break;
                case AgentTurnEvent.Completed completed:
                    await FlushDeltasAsync().ConfigureAwait(true);
                    giReceipt ??= completed.GiReceipt;
                    break;
                case AgentTurnEvent.Finished:
                    await FlushDeltasAsync().ConfigureAwait(true);
                    break;
                case AgentTurnEvent.TurnFailed { Cancelled: true }:
                    await FlushDeltasAsync().ConfigureAwait(true);
                    cancelledByStop = true;
                    break;
                case AgentTurnEvent.TurnFailed failed when AgentTurnHelpers.IsCallerStopMessage(failed.Message):
                    await FlushDeltasAsync().ConfigureAwait(true);
                    cancelledByStop = true;
                    break;
                case AgentTurnEvent.TurnFailed failed:
                    await FlushDeltasAsync().ConfigureAwait(true);
                    failureError = AgentTurnHelpers.SanitizeTurnError(failed.Message);
                    break;
            }
        }

        await FlushDeltasAsync().ConfigureAwait(true);
        var singleTool = completedTools.Count == 1 ? completedTools[0] : null;
        giReceipt ??= resonanceProvider.CurrentReceipt;
        if (giReceipt is { UsedSystemOneFastPath: true } && !string.IsNullOrWhiteSpace(resonanceProvider.FastPathModelId))
        {
            actualModelId = resonanceProvider.FastPathModelId;
        }

        return (singleTool, actualModelId, failureError, giReceipt, cancelledByStop);
    }

    private async Task<(string? SingleTool, string? ActualModelId, GiTurnReceipt? GiReceipt)> RunFallbackLlmAgentAsync(
        string handle,
        ModelSelection? resolvedModel,
        string instructions,
        AiMessage[] transcript,
        string? windowSummary,
        AiMessage inputMessage,
        IConversation conversation,
        string replyId,
        AgentDefinition? seated,
        IServiceProvider? scopedServices,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        string conversationKey,
        IntoChat.OS.Modules.AI.Resonance.Application.ResonanceContextProvider resonanceProvider,
        string? actualModelId,
        CancellationToken turnCt)
    {
        var llm = brain.Get<ILLM>();
        using var llmAdapter = new LlmContractChatClient(llm, resolvedModel);
        var fallbackTools = new List<string>();
        using var fastPathClient = new IntoChat.OS.Modules.AI.Resonance.Application.SystemOneFastPathChatClient(
            llmAdapter,
            resonanceProvider,
            scopedServices,
            edge,
            capturedCaller,
            conversationKey,
            replyId,
            seated,
            onEventAsync: async (ev, evCt) =>
            {
                switch (ev)
                {
                    case AgentTurnEvent.ToolStarted ts:
                        await conversation.RecordToolCall(replyId, ts.CallId, ts.Name, ts.Arguments, evCt).ConfigureAwait(true);
                        break;
                    case AgentTurnEvent.ToolCompleted tc:
                        fallbackTools.Add(tc.Name);
                        await conversation.RecordToolResult(replyId, tc.CallId, tc.Name, tc.Result, ok: true, evCt).ConfigureAwait(true);
                        break;
                    case AgentTurnEvent.ToolFailed tf:
                        await conversation.RecordToolResult(replyId, tf.CallId, tf.Name, tf.Message, ok: false, evCt).ConfigureAwait(true);
                        break;
                }
            });

        var historyMessages = new List<ChatMessage>(transcript.Length + 1);
        if (!string.IsNullOrWhiteSpace(windowSummary))
        {
            historyMessages.Add(new(ChatRole.System, "Earlier conversation summary:\n" + windowSummary.Trim()));
        }
        historyMessages.AddRange(transcript.Select(InferenceMapping.ToChatMessage));

        var agent = new global::Microsoft.Agents.AI.ChatClientAgent(
            fastPathClient,
            new global::Microsoft.Agents.AI.ChatClientAgentOptions
            {
                Name = handle,
                UseProvidedChatClientAsIs = true,
                ChatOptions = new ChatOptions { Instructions = instructions, ModelId = resolvedModel?.Model },
                ChatHistoryProvider = new FixedHistoryProvider(historyMessages),
                AIContextProviders = [resonanceProvider],
            },
            loggerFactory);

        using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
        {
            var session = await agent.CreateSessionAsync(turnCt).ConfigureAwait(true);
            await foreach (var update in agent.RunStreamingAsync([InferenceMapping.ToChatMessage(inputMessage)], session, cancellationToken: turnCt).ConfigureAwait(true))
            {
                if (!string.IsNullOrEmpty(update.Text))
                {
                    await conversation.StreamDelta(replyId, update.Text, turnCt).ConfigureAwait(true);
                }
            }
        }

        var singleTool = fallbackTools.Count == 1 ? fallbackTools[0] : null;
        var giReceipt = resonanceProvider.CurrentReceipt;
        if (giReceipt is { UsedSystemOneFastPath: true } && !string.IsNullOrWhiteSpace(resonanceProvider.FastPathModelId))
        {
            actualModelId = resonanceProvider.FastPathModelId;
        }

        return (singleTool, actualModelId, giReceipt);
    }

    private async Task<(Caller? CapturedCaller, string? Refusal)> ResolveCallerAsync(
        bool isSharedRoom,
        EdgeAuthority? edge,
        IServiceProvider? scopedServices,
        string? originPersonAccount,
        string replyId,
        string conversationKey,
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

        var stampedAuthor = string.IsNullOrWhiteSpace(originPersonAccount) ? null : originPersonAccount.Trim();
        IntoChat.OS.Modules.Identity.Contracts.Accounts.BrainOwnerStamp? ownerStamp = null;
        Exception? ownerStampFailure = null;
        var identityClient = scopedServices!.GetService<IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient>();
        if (identityClient is not null)
        {
            try
            {
                ownerStamp = await IntoChat.OS.Modules.Identity.Contracts.Accounts.BrainOwners
                    .ResolveOwnerStampAsync(identityClient, brainId, turnCt).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ownerStampFailure = ex;
            }
        }

        if (ownerStamp is not null
            && (stampedAuthor is null
                || string.Equals(stampedAuthor, ownerStamp.AccountId, StringComparison.Ordinal)
                || string.Equals(stampedAuthor, ownerStamp.PrincipalId, StringComparison.Ordinal)
                || string.Equals(stampedAuthor, brainId.Value, StringComparison.Ordinal)))
        {
            return (ownerStamp.ToPersonCaller(edge), null);
        }

        if (stampedAuthor is not null && identityClient is not null)
        {
            var account = await identityClient.ReadAccount(stampedAuthor).ConfigureAwait(true);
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

    private async Task<string?> TryBeginTurnWorkAsync(bool isSharedRoom, string handle, string recallQuery, string replyId, int maxTurnSteps, string conversationKey, CancellationToken ct)
    {
        if (isSharedRoom || context.ClassOf("ai.work") is null) { return null; }
        try
        {
            var titlePreview = string.IsNullOrWhiteSpace(recallQuery)
                ? $"@{handle} turn"
                : (recallQuery.Length <= 72 ? recallQuery.Trim() : recallQuery[..72].Trim() + "…");
            var workSnap = await brain.Get<IWork>(IWork.DefaultKey).Begin(
                owner: "ai.turn-engine",
                key: $"turn:{replyId}",
                title: titlePreview,
                total: maxTurnSteps,
                conversationKey: conversationKey,
                ct: ct).ConfigureAwait(true);
            return workSnap.WorkId;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Optional IWork turn tracking Begin skipped for {ReplyId}.", replyId);
            return null;
        }
    }

    private async Task TryAdvanceTurnWorkAsync(string? workId, int completedStepCount, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workId) || context.ClassOf("ai.work") is null) { return; }
        try
        {
            await brain.Get<IWork>(IWork.DefaultKey).Advance(workId, completedStepCount, completedStepCount, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Optional IWork turn Advance skipped for {WorkId}.", workId);
        }
    }

    private async Task TryFinishTurnWorkAsync(string? workId, string terminalPhase, string? error, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workId) || context.ClassOf("ai.work") is null) { return; }
        try
        {
            var work = brain.Get<IWork>(IWork.DefaultKey);
            switch (terminalPhase)
            {
                case "completed": await work.Complete(workId, ct).ConfigureAwait(true); break;
                case "cancelled": _ = await work.Cancel(workId, error ?? "Stopped by caller.", ct).ConfigureAwait(true); break;
                default: await work.Fail(workId, error ?? "Turn failed.", ct).ConfigureAwait(true); break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Optional IWork turn completion ({Phase}) skipped for {WorkId}.", terminalPhase, workId);
        }
    }

    private async Task<SystemOneHint?> TryResolveSystemOneHintAsync(string userMessage)
    {
        if (string.IsNullOrWhiteSpace(userMessage) || context.ClassOf("ai.venn") is null) { return null; }
        var options = services?.GetService<IOptions<AIOptions>>()?.Value.SystemOne;
        if (options is { FastPath: false }) { return null; }
        var minConfidence = options?.FastPathConfidence ?? 0.92;
        try
        {
            var choice = await brain.Get<IVennSystemOne>(MemoryConsolidationNeuron.ToolPrecedentsKey).ChooseForText(userMessage).ConfigureAwait(true);
            if (!choice.Abstained && !string.IsNullOrWhiteSpace(choice.ChosenAction) && choice.Confidence >= minConfidence)
            {
                return new SystemOneHint(choice.ChosenAction, choice.Confidence);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "System-1 tool precedent lookup skipped.");
        }

        return null;
    }

    private async Task<string> LoadMemoryBlockAsync(string userMessage, string? explicitRecallContextKey, string? memoryScopeKey, CancellationToken ct)
    {
        using var recallSpan = MemoryTelemetry.Source.StartActivity("memory.turn.preload");
        recallSpan?.SetTag("brain.id", brainId.Value);
        var activeScope = MemoryContextProjector.PrimaryScope(memoryScopeKey);

        if (context.ClassOf(IBrainMemory.NeuronType) is not null)
        {
            try
            {
                var unified = await brain.Get<IBrainMemory>(IBrainMemory.DefaultKey)
                    .AssembleTurnPack(userMessage, activeScope: activeScope, limit: 8, ct: ct)
                    .WaitAsync(ct).ConfigureAwait(true);
                recallSpan?.SetTag("memory.recall_lines", unified.RecalledLines.Length);
                recallSpan?.SetTag("memory.owner_rules", unified.StandingRules.Length);
                await TryWriteRecallContextAsync(explicitRecallContextKey, unified.RecalledLines, ct).ConfigureAwait(true);
                return unified.FormattedInstructionsBlock;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Unified IBrainMemory turn preload skipped; falling back to direct memory grains.");
            }
        }

        var packTask = TryRecallPackAsync(userMessage, activeScope, ct);
        var personalTask = TryBuildPersonalTurnContextAsync(userMessage, ct);
        var sliceTask = TryReadUserSliceAsync(activeScope, ct);
        await Task.WhenAll(packTask, personalTask, sliceTask).ConfigureAwait(true);

        var projected = MemoryContextProjector.Project(
            await packTask.ConfigureAwait(true),
            await personalTask.ConfigureAwait(true),
            await sliceTask.ConfigureAwait(true),
            limit: 8);
        await TryWriteRecallContextAsync(explicitRecallContextKey, projected.RecalledLines, ct).ConfigureAwait(true);
        recallSpan?.SetTag("memory.recall_lines", projected.RecalledLines.Length);
        recallSpan?.SetTag("memory.owner_rules", projected.StandingRules.Length);
        return projected.FormattedInstructionsBlock;
    }

    private async Task TryWriteRecallContextAsync(string? explicitRecallContextKey, string[] recalledLines, CancellationToken ct)
    {
        if (explicitRecallContextKey is null || recalledLines.Length == 0 || context.ClassOf("agent-context") is null) { return; }
        try
        {
            var ctx = brain.Get<IAgentContext>(ConversationSupport.NormalizeContextNeuronId(brainId, explicitRecallContextKey));
            await ctx.Set(new ContextEntry("recall", string.Join('\n', recalledLines), [], [])).WaitAsync(ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Writing seated memory recall context failed.");
        }
    }

    private async Task<MemoryRecallPack?> TryRecallPackAsync(string userMessage, string activeScope, CancellationToken ct)
    {
        try
        {
            var scopes = MemoryContextProjector.ReadScopes(activeScope);
            if (scopes.Length <= 1)
            {
                return await brain.Get<IMemory>(activeScope).RecallPack(userMessage, activeScope: activeScope, limit: 8).WaitAsync(ct).ConfigureAwait(true);
            }

            var tasks = scopes.Select(scope => brain.Get<IMemory>(scope).RecallPack(userMessage, activeScope: activeScope, limit: 8).WaitAsync(ct)).ToArray();
            await Task.WhenAll(tasks).ConfigureAwait(true);
            var rules = new List<MemoryNote>();
            var items = new List<MemoryRecallHit>();
            var seenRules = new HashSet<string>(StringComparer.Ordinal);
            var seenItems = new HashSet<string>(StringComparer.Ordinal);
            foreach (var task in tasks)
            {
                var part = await task.ConfigureAwait(true);
                foreach (var rule in part.OwnerRules) { if (seenRules.Add($"{rule.Scope}#{rule.Id}")) { rules.Add(rule); } }
                foreach (var hit in part.RecalledItems) { if (seenItems.Add(hit.Id)) { items.Add(hit); } }
            }

            return new MemoryRecallPack([.. rules.OrderByDescending(static r => r.Importance).Take(8)], [.. items.OrderByDescending(static i => i.Score).Take(8)]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Memory recall skipped during turn setup.");
            return null;
        }
    }

    private async Task<PersonalTurnContext?> TryBuildPersonalTurnContextAsync(string userMessage, CancellationToken ct)
    {
        if (context.ClassOf("ai.personal-memory") is null) { return null; }
        try
        {
            return await brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).BuildTurnContext(userMessage, limit: 8, ct: ct).WaitAsync(ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Unified Qdrant/RelateDB pre-turn recall skipped during turn setup.");
            return null;
        }
    }

    private async Task<string?> TryReadUserSliceAsync(string activeScope, CancellationToken ct)
    {
        if (context.ClassOf(IWorkingMemory.NeuronType) is null) { return null; }
        try
        {
            var companionKey = IntoChat.OS.Modules.AI.Memory.MemoryScope.TryParseKey(activeScope, out var scope) && scope.IsAgentAssignable ? activeScope : IWorkingMemory.DefaultKey;
            var slice = await brain.Get<IWorkingMemory>(companionKey).GetSlice(WorkingMemorySliceKind.User).WaitAsync(ct).ConfigureAwait(true);
            return slice?.Content;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "WorkingMemory User slice read skipped during turn setup.");
            return null;
        }
    }

    private async Task<string> LoadCodebaseBlockAsync(CancellationToken ct)
    {
        try
        {
            if (context.ClassOf("codebase.session") is null) { return string.Empty; }
            var session = brain.Get<IntoChat.OS.Modules.Apps.Session.ICodebaseSession>(IntoChat.OS.Modules.Apps.Session.ICodebaseSession.Key(brainId));
            var state = await session.State(ct).ConfigureAwait(true);
            var selection = state.Selection;
            if (selection is null || selection.Kind == IntoChat.OS.Modules.Apps.Session.CodebaseSelectionKind.None) { return string.Empty; }
            var tasks = state.Tasks ?? [];
            var active = tasks.Where(static t => t.IsActive).Take(6).ToArray();
            var lines = new StringBuilder();
            lines.Append("Codebase session pointer:").AppendLine().Append("- ").AppendLine(selection.Describe());
            if (!string.IsNullOrWhiteSpace(state.Repository)) { lines.Append("- Repository: ").AppendLine(state.Repository); }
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
}
