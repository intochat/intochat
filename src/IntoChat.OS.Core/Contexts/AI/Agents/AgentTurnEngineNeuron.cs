using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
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
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Agents;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using DigitalBrain.UI;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Kernel Substrate turn engine neuron (<c>ai.turn-engine</c>, Two-Plane DDD OS).
/// Enforces <c>security.posture</c> interrupts, slices conversations atomically via <see cref="IConversation.BeginTurnSlice"/>,
/// preloads unified memory &amp; System-1 tool precedents, executes the <see cref="global::Microsoft.Agents.AI"/> runtime,
/// persists compaction checkpoints via <see cref="IConversation.AppendCompactionCheckpoint"/>, and streams replies.
/// </summary>
[Neuron("ai.turn-engine")]
internal sealed class AgentTurnEngineNeuron(
    IServiceProvider? services = null,
    IModelInference? inference = null,
    ILogger<AgentTurnEngineNeuron>? logger = null,
    ILoggerFactory? loggerFactory = null)
    : DigitalBrain.Neurons.Neuron, IAgentTurnEngine
{
    private const int DefaultMaxModelCalls = 32;

    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeTurns = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<AgentTurnOutcome>> _inFlightByMessageKey = new(StringComparer.Ordinal);
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<AgentTurnEngineNeuron>.Instance;

    public Task CancelTurnAsync(string replyId)
    {
        if (!string.IsNullOrWhiteSpace(replyId) && _activeTurns.TryGetValue(replyId, out var cts))
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException ex) { _logger.LogDebug(ex, "Turn cancellation source for {ReplyId} was already disposed.", replyId); }
        }
        return Task.CompletedTask;
    }

    [On]
    public Task On(AgentRequestRouted routed)
    {
        ArgumentNullException.ThrowIfNull(routed);
        var conversationKey = NormalizeConversationKey($"conversations/{routed.ConversationId}", Id.Brain);
        return ExecuteTurnAsync(new AgentTurnRequest(
            routed.TargetHandle,
            conversationKey,
            routed.Text,
            routed.EntryId,
            ModelId: routed.ModelId,
            OriginPersonAccount: routed.OriginPersonAccount));
    }

    public Task<AgentTurnOutcome> ExecuteTurnAsync(AgentTurnRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var conversationKey = NormalizeConversationKey(request.ConversationKey, Id.Brain);
        if (string.IsNullOrWhiteSpace(request.MessageId))
        {
            return ExecuteTurnCoreAsync(request, conversationKey, ct);
        }

        var dedupKey = $"{conversationKey}::{request.MessageId.Trim()}";
        var task = _inFlightByMessageKey.GetOrAdd(dedupKey, _ => RunDeduplicatedAsync(dedupKey, request, conversationKey, ct));
        return task;
    }

    private async Task<AgentTurnOutcome> RunDeduplicatedAsync(
        string dedupKey,
        AgentTurnRequest request,
        string conversationKey,
        CancellationToken ct)
    {
        try
        {
            return await ExecuteTurnCoreAsync(request, conversationKey, ct).ConfigureAwait(true);
        }
        finally
        {
            _inFlightByMessageKey.TryRemove(dedupKey, out _);
        }
    }

    private async Task<AgentTurnOutcome> ExecuteTurnCoreAsync(
        AgentTurnRequest request,
        string conversationKey,
        CancellationToken ct)
    {
        // Kernel-enforced security.posture gate: no Cortex script may bypass owner pause.
        if (Context.ClassOf("agent-context") is not null)
        {
            try
            {
                var postureId = ConversationSupport.NormalizeContextNeuronId(Id.Brain, SecurityPosture.Key);
                var posture = await Brain.Get<IAgentContext>(postureId).Read().ConfigureAwait(true);
                if (posture.Entries.Any(static e =>
                    e.EffectiveTags.Contains(ContextTags.Interrupt, StringComparer.Ordinal)
                    && e.Provenance is { Trust: ContextTrust.User or ContextTrust.Platform }))
                {
                    return new AgentTurnOutcome(false, Error: "Agent turns are paused by security.posture interrupt.");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "ai.turn-engine posture check skipped.");
            }
        }

        var defaultAgent = (services?.GetService<ConversationDefaults>() ?? ConversationDefaults.Generic).DefaultAgentId;
        var handle = string.IsNullOrWhiteSpace(request.AgentHandle) ? defaultAgent : request.AgentHandle.Trim().TrimStart('@');
        var conversation = Brain.Get<IConversation>(conversationKey);

        // Quick validation before opening a reply run when UserMessage is blank and no attachment was posted.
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
            // Pre-cancelled by Stop() before BeginTurnSlice arrived.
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
                ? [.. seatedContexts.Concat(baselineContexts).Select(c => NormalizeContextKey(c, Id.Brain.Value)).Distinct(StringComparer.Ordinal)]
                : baselineContexts;
        var resolvedModel = ResolveTurnModel(request.ModelId, seated?.Model);
        var attachmentStore = services?.GetService<FileAttachmentStore>();
        var supportsVision = DoesModelSupportVision(resolvedModel, services?.GetService<ModelCatalog>());

        // Load attachment bytes ONLY for post-summary entries + the current prompt (eliminating 1,024-entry read amplification).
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
                Id.Brain,
                activeSaids,
                attachmentStore,
                supportsVision,
                ct).ConfigureAwait(true);
        }

        var window = ModelContext.FromEntries(postSummaryEntries, attachmentResolver, forceSpeakerAttribution: isSharedRoom);
        var transcript = window.Messages;
        var windowSummary = !string.IsNullOrWhiteSpace(slice.LatestSummary) ? slice.LatestSummary : window.Summary;
        if (!isSharedRoom && seated?.MaxHistoryMessages is int maxHistory and > 0 && transcript.Length > maxHistory)
        {
            var overflow = transcript[..^maxHistory];
            transcript = transcript[^maxHistory..];
            var summaryText = "Earlier conversation summary: " + string.Join(
                " | ",
                overflow.Select(static m => $"{m.Role}: {string.Concat(m.Content.OfType<AiText>().Select(static t => t.Text))}"));

            var explicitSummaryCtx = seated.Contexts?.FirstOrDefault(static c =>
                c.EndsWith("conversation.summary", StringComparison.Ordinal)
                && !string.Equals(c, "context/conversation.summary", StringComparison.Ordinal));
            var hasOnlySummaryCtx = seated.Contexts is { Length: 1 } && seated.Contexts[0].EndsWith("conversation.summary", StringComparison.Ordinal);
            var targetSummaryCtx = explicitSummaryCtx ?? (hasOnlySummaryCtx ? seated.Contexts![0] : null);
            if (targetSummaryCtx is not null && Context.ClassOf("agent-context") is not null)
            {
                try
                {
                    var ctx = Brain.Get<IAgentContext>(ConversationSupport.NormalizeContextNeuronId(Id.Brain, targetSummaryCtx));
                    await ctx.Set(new ContextEntry("summary", summaryText, [], [])).WaitAsync(ct).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "Writing seated conversation summary context failed.");
                }
            }
            else
            {
                windowSummary = string.IsNullOrWhiteSpace(windowSummary)
                    ? summaryText["Earlier conversation summary: ".Length..]
                    : windowSummary + " | " + summaryText["Earlier conversation summary: ".Length..];
            }
        }

        var ownerRulesBlock = string.Empty;
        SystemOneHint? fastPathHint = null;
        var hasResonanceField = !isSharedRoom && Context.ClassOf("ai.resonance") is not null;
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

        var instructions = BuildInstructions(handle, seated, ownerRulesBlock, await LoadCodebaseBlockAsync(ct).ConfigureAwait(true));
        var maxTurnSteps = Math.Clamp(seated?.MaxModelCalls ?? DefaultMaxModelCalls, 1, 512);
        string? turnWorkId = null;
        if (!isSharedRoom && Context.ClassOf("ai.work") is not null)
        {
            try
            {
                var titlePreview = string.IsNullOrWhiteSpace(recallQuery)
                    ? $"@{handle} turn"
                    : (recallQuery.Length <= 72 ? recallQuery.Trim() : recallQuery[..72].Trim() + "…");
                var workSnap = await Brain.Get<IWork>(IWork.DefaultKey).Begin(
                    owner: "ai.turn-engine",
                    key: $"turn:{replyHandle.ReplyId}",
                    title: titlePreview,
                    total: maxTurnSteps,
                    conversationKey: conversationKey,
                    ct: ct).ConfigureAwait(true);
                turnWorkId = workSnap.WorkId;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Optional IWork turn tracking Begin skipped for {ReplyId}.", replyHandle.ReplyId);
            }
        }

        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _activeTurns[replyHandle.ReplyId] = turnCts;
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
            var capturedCaller = Context.Caller;
            if (!isSharedRoom && edge is not null)
            {
                if (capturedCaller?.Actor is Actor.App { For: { } forPerson } && capturedCaller.Brain == Id.Brain)
                {
                    capturedCaller = edge.Agent(forPerson, Id.Brain, replyHandle.ReplyId);
                }
                else if (capturedCaller?.For is null)
                {
                    var stampedAuthor = string.IsNullOrWhiteSpace(request.OriginPersonAccount)
                        ? null
                        : request.OriginPersonAccount.Trim();
                    IntoChat.OS.Modules.Identity.Contracts.Accounts.BrainOwnerStamp? ownerStamp = null;
                    Exception? ownerStampFailure = null;
                    var identityClient = scopedServices!.GetService<IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient>();
                    if (identityClient is not null)
                    {
                        try
                        {
                            ownerStamp = await IntoChat.OS.Modules.Identity.Contracts.Accounts.BrainOwners
                                .ResolveOwnerStampAsync(identityClient, Id.Brain, turnCt).ConfigureAwait(true);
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
                            || string.Equals(stampedAuthor, Id.Brain.Value, StringComparison.Ordinal)))
                    {
                        capturedCaller = ownerStamp.ToPersonCaller(edge);
                    }
                    else if (stampedAuthor is not null && identityClient is not null)
                    {
                        var account = await identityClient.ReadAccount(stampedAuthor).ConfigureAwait(true);
                        var principal = !string.IsNullOrWhiteSpace(account?.OwnerPrincipalId) ? account.OwnerPrincipalId : stampedAuthor;
                        var accountId = !string.IsNullOrWhiteSpace(account?.AccountId) ? account.AccountId : stampedAuthor;
                        capturedCaller = edge.Person(principal, accountId, Id.Brain);
                    }
                    else if (stampedAuthor is not null)
                    {
                        capturedCaller = edge.Person(stampedAuthor, stampedAuthor, Id.Brain);
                    }
                    else
                    {
                        var refusal = $"No person is behind this turn on brain '{Id.Brain.Value}': the caller carries no kernel-stamped person and the brain directory resolved no owner.";
                        _logger.LogWarning(ownerStampFailure, "Refusing agent turn for {ConversationKey} on brain {BrainId}: {Refusal}", conversationKey, Id.Brain.Value, refusal);
                        await conversation.FailReply(replyHandle.ReplyId, refusal, turnCt).ConfigureAwait(true);
                        return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: refusal);
                    }
                }
            }

            var inputSender = isSharedRoom && !string.IsNullOrWhiteSpace(request.OriginPersonAccount)
                ? new SenderIdentity(request.OriginPersonAccount.Trim(), request.OriginPersonAccount.Trim(), SenderKind.Human)
                : null;
            var inputText = isSharedRoom && inputSender is not null
                ? FrameRoomSpeakerText(inputSender, request.UserMessage)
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

            IResonanceField? resonanceField = hasResonanceField
                ? Brain.Get<IResonanceField>(IResonanceField.DefaultKey)
                : null;
            IDecisionGate? decisionGate = !isSharedRoom && Context.ClassOf("ai.decision-gate") is not null
                ? Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey)
                : null;
            IEntityPerception? entityPerception = !isSharedRoom && Context.ClassOf("ai.perception") is not null
                ? Brain.Get<IEntityPerception>(IEntityPerception.DefaultKey)
                : null;
            IDocumentationEntity? documentationEntity = !isSharedRoom && Context.ClassOf("ai.entity.docs") is not null
                ? Brain.Get<IDocumentationEntity>(IDocumentationEntity.DefaultKey)
                : null;

            var resonanceProvider = new IntoChat.OS.Modules.AI.Resonance.Application.ResonanceContextProvider(
                new IntoChat.OS.Modules.AI.Resonance.Application.ResonanceTurnContext(
                    Brain: Id.Brain,
                    ReplyId: replyHandle.ReplyId,
                    ConversationKey: conversationKey,
                    RecallQuery: recallQuery,
                    CurrentSaid: currentSaid,
                    Seated: seated,
                    ScopedServices: scopedServices,
                    Edge: edge,
                    CapturedCaller: capturedCaller,
                    ResonanceField: resonanceField,
                    DecisionGate: decisionGate,
                    EntityPerception: entityPerception,
                    DocumentationEntity: documentationEntity,
                    IsSharedRoom: isSharedRoom));

            if (canRunTurnLoop)
            {
                var plan = new TurnPlan(
                    ScopeId: Id.Brain.Value,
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

                var loop = new AgentTurnLoop(
                    scopedServices!,
                    logger: loggerFactory?.CreateLogger<AgentTurnLoop>(),
                    loggerFactory: loggerFactory);
                var completedTools = new List<string>();
                var fullReplyAccum = new StringBuilder();
                var deltaBuffer = new StringBuilder();

                async Task FlushDeltasAsync()
                {
                    if (deltaBuffer.Length == 0)
                    {
                        return;
                    }

                    var batch = deltaBuffer.ToString();
                    deltaBuffer.Clear();
                    await conversation.StreamDelta(replyHandle.ReplyId, batch, turnCt).ConfigureAwait(true);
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
                    if (!moved)
                    {
                        break;
                    }

                    switch (enumerator.Current)
                    {
                        case AgentTurnEvent.ModelSelected selected when !string.IsNullOrWhiteSpace(selected.Model.Model):
                            actualModelId = selected.Model.Model;
                            break;
                        case AgentTurnEvent.TextChunk { Content.Length: > 0 } chunk:
                            fullReplyAccum.Append(chunk.Content);
                            deltaBuffer.Append(chunk.Content);
                            // Coalesce micro-tokens up to 48 chars while flushing immediately once a phrase boundary or chunk arrives.
                            if (deltaBuffer.Length >= 48 || chunk.Content.IndexOfAny([' ', '\n', '.', '!', '?']) >= 0)
                            {
                                await FlushDeltasAsync().ConfigureAwait(true);
                            }
                            break;
                        case AgentTurnEvent.ToolStarted toolStarted:
                            await FlushDeltasAsync().ConfigureAwait(true);
                            await conversation.RecordToolCall(replyHandle.ReplyId, toolStarted.CallId, toolStarted.Name, toolStarted.Arguments, turnCt).ConfigureAwait(true);
                            break;
                        case AgentTurnEvent.ToolCompleted toolCompleted:
                            await FlushDeltasAsync().ConfigureAwait(true);
                            completedTools.Add(toolCompleted.Name);
                            await conversation.RecordToolResult(replyHandle.ReplyId, toolCompleted.CallId, toolCompleted.Name, toolCompleted.Result, ok: true, turnCt).ConfigureAwait(true);
                            await TryAdvanceTurnWorkAsync(turnWorkId, completedTools.Count, turnCt).ConfigureAwait(true);
                            break;
                        case AgentTurnEvent.ToolFailed toolFailed:
                            await FlushDeltasAsync().ConfigureAwait(true);
                            await conversation.RecordToolResult(replyHandle.ReplyId, toolFailed.CallId, toolFailed.Name, toolFailed.Message, ok: false, turnCt).ConfigureAwait(true);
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
                        case AgentTurnEvent.TurnFailed failed when IsCallerStopMessage(failed.Message):
                            await FlushDeltasAsync().ConfigureAwait(true);
                            cancelledByStop = true;
                            break;
                        case AgentTurnEvent.TurnFailed failed:
                            await FlushDeltasAsync().ConfigureAwait(true);
                            failureError = SanitizeTurnError(failed.Message);
                            break;
                    }
                }

                await FlushDeltasAsync().ConfigureAwait(true);
                if (completedTools.Count == 1)
                {
                    singleTool = completedTools[0];
                }

                giReceipt ??= resonanceProvider.CurrentReceipt;
                if (giReceipt is { UsedSystemOneFastPath: true } && !string.IsNullOrWhiteSpace(resonanceProvider.FastPathModelId))
                {
                    actualModelId = resonanceProvider.FastPathModelId;
                }
            }
            else
            {
                // Minimal TestOS fallback when tests bind a fake [Neuron("ai.llm")] without ModelCatalog in DI:
                // adapt ILLM directly into ChatClientAgent with the exact same ResonanceContextProvider so 100% of turns
                // run the official Microsoft.Agents.AI two-phase AIContextProvider lifecycle without ILLM.StreamTurn.
                var llm = Brain.Get<ILLM>();
                using var llmAdapter = new LlmContractChatClient(llm, resolvedModel);
                var fallbackTools = new List<string>();
                using var fastPathClient = new IntoChat.OS.Modules.AI.Resonance.Application.SystemOneFastPathChatClient(
                    llmAdapter,
                    resonanceProvider,
                    scopedServices,
                    edge,
                    capturedCaller,
                    conversationKey,
                    replyHandle.ReplyId,
                    seated,
                    onEventAsync: async (ev, evCt) =>
                    {
                        switch (ev)
                        {
                            case AgentTurnEvent.ToolStarted ts:
                                await conversation.RecordToolCall(replyHandle.ReplyId, ts.CallId, ts.Name, ts.Arguments, evCt).ConfigureAwait(true);
                                break;
                            case AgentTurnEvent.ToolCompleted tc:
                                fallbackTools.Add(tc.Name);
                                await conversation.RecordToolResult(replyHandle.ReplyId, tc.CallId, tc.Name, tc.Result, ok: true, evCt).ConfigureAwait(true);
                                break;
                            case AgentTurnEvent.ToolFailed tf:
                                await conversation.RecordToolResult(replyHandle.ReplyId, tf.CallId, tf.Name, tf.Message, ok: false, evCt).ConfigureAwait(true);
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
                        ChatOptions = new ChatOptions
                        {
                            Instructions = instructions,
                            ModelId = resolvedModel?.Model,
                        },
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
                            await conversation.StreamDelta(replyHandle.ReplyId, update.Text, turnCt).ConfigureAwait(true);
                        }
                    }
                }

                if (fallbackTools.Count == 1)
                {
                    singleTool = fallbackTools[0];
                }

                giReceipt = resonanceProvider.CurrentReceipt;
                if (giReceipt is { UsedSystemOneFastPath: true } && !string.IsNullOrWhiteSpace(resonanceProvider.FastPathModelId))
                {
                    actualModelId = resonanceProvider.FastPathModelId;
                }
            }
        }
        catch (OperationCanceledException) when (turnCts.IsCancellationRequested)
        {
            _logger.LogDebug("AgentTurnEngineNeuron turn cancelled for {ConversationKey}.", conversationKey);
            cancelledByStop = true;
        }
        catch (Exception ex) when (turnCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "AgentTurnEngineNeuron turn cancelled during teardown for {ConversationKey}.", conversationKey);
            cancelledByStop = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failureError = SanitizeTurnError(ex.Message);
            _logger.LogWarning(ex, "AgentTurnEngineNeuron turn failed for {ConversationKey}.", conversationKey);
        }
        finally
        {
            _activeTurns.TryRemove(replyHandle.ReplyId, out _);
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
            if (!isSharedRoom && Context.ClassOf("codebase.session") is not null)
            {
                try
                {
                    _ = await Brain.Get<IntoChat.OS.Modules.Apps.Session.ICodebaseSession>(
                        IntoChat.OS.Modules.Apps.Session.ICodebaseSession.Key(Id.Brain))
                        .AttachGiReceipt(giReceipt, ct)
                        .ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "Optional codebase.session AttachGiReceipt skipped for {ReplyId}.", replyHandle.ReplyId);
                }
            }
        }

        await conversation.CompleteReply(replyHandle.ReplyId, cards: null, singleTool: singleTool, ct: ct, modelId: actualModelId).ConfigureAwait(true);
        return new AgentTurnOutcome(true, ReplyMessageId: replyHandle.EntryId.Value);
    }

    internal static bool IsCallerStopMessage(string? message) =>
        !string.IsNullOrWhiteSpace(message)
        && string.Equals(message.Trim(), "Stopped by caller.", StringComparison.OrdinalIgnoreCase);

    internal static string SanitizeTurnError(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "The assistant ran into a temporary error. Please try again.";
        }

        var trimmed = raw.Trim();
        if (trimmed.Contains("Response did not arrive on time", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("TimeoutException", StringComparison.OrdinalIgnoreCase))
        {
            return "The assistant took too long to respond. Please try again.";
        }

        if (trimmed.Contains('\n')
            || trimmed.Contains("IsAlwaysInterleave", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("neuron.host/", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("Orleans.", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("System.", StringComparison.Ordinal)
            || trimmed.Contains("Microsoft.", StringComparison.Ordinal)
            || trimmed.Contains("   at ", StringComparison.Ordinal))
        {
            return "The assistant ran into a temporary error. Please try again.";
        }

        return trimmed;
    }

    private async Task TryAdvanceTurnWorkAsync(string? workId, int completedStepCount, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workId) || Context.ClassOf("ai.work") is null)
        {
            return;
        }

        try
        {
            await Brain.Get<IWork>(IWork.DefaultKey).Advance(workId, completedStepCount, completedStepCount, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Optional IWork turn Advance skipped for {WorkId}.", workId);
        }
    }

    private async Task TryFinishTurnWorkAsync(string? workId, string terminalPhase, string? error, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workId) || Context.ClassOf("ai.work") is null)
        {
            return;
        }

        try
        {
            var work = Brain.Get<IWork>(IWork.DefaultKey);
            switch (terminalPhase)
            {
                case "completed":
                    await work.Complete(workId, ct).ConfigureAwait(true);
                    break;
                case "cancelled":
                    _ = await work.Cancel(workId, error ?? "Stopped by caller.", ct).ConfigureAwait(true);
                    break;
                default:
                    await work.Fail(workId, error ?? "Turn failed.", ct).ConfigureAwait(true);
                    break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Optional IWork turn completion ({Phase}) skipped for {WorkId}.", terminalPhase, workId);
        }
    }

    private async Task<SystemOneHint?> TryResolveSystemOneHintAsync(string userMessage)
    {
        if (string.IsNullOrWhiteSpace(userMessage) || Context.ClassOf("ai.venn") is null)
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
            var choice = await Brain.Get<IVennSystemOne>(MemoryConsolidationNeuron.ToolPrecedentsKey)
                .ChooseForText(userMessage)
                .ConfigureAwait(true);
            if (!choice.Abstained
                && !string.IsNullOrWhiteSpace(choice.ChosenAction)
                && choice.Confidence >= minConfidence)
            {
                return new SystemOneHint(choice.ChosenAction, choice.Confidence);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "System-1 tool precedent lookup skipped.");
        }

        return null;
    }

    private async Task<string> LoadMemoryBlockAsync(string userMessage, string? explicitRecallContextKey, string? memoryScopeKey, CancellationToken ct)
    {
        using var recallSpan = MemoryTelemetry.Source.StartActivity("memory.turn.preload");
        recallSpan?.SetTag("brain.id", Id.Brain.Value);
        var activeScope = MemoryContextProjector.PrimaryScope(memoryScopeKey);

        if (Context.ClassOf(IBrainMemory.NeuronType) is not null)
        {
            try
            {
                var unified = await Brain.Get<IBrainMemory>(IBrainMemory.DefaultKey)
                    .AssembleTurnPack(userMessage, activeScope: activeScope, limit: 8, ct: ct)
                    .WaitAsync(ct)
                    .ConfigureAwait(true);
                recallSpan?.SetTag("memory.recall_lines", unified.RecalledLines.Length);
                recallSpan?.SetTag("memory.owner_rules", unified.StandingRules.Length);

                if (explicitRecallContextKey is not null
                    && unified.RecalledLines.Length > 0
                    && Context.ClassOf("agent-context") is not null)
                {
                    try
                    {
                        var ctx = Brain.Get<IAgentContext>(ConversationSupport.NormalizeContextNeuronId(Id.Brain, explicitRecallContextKey));
                        await ctx.Set(new ContextEntry("recall", string.Join('\n', unified.RecalledLines), [], [])).WaitAsync(ct).ConfigureAwait(true);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogDebug(ex, "Writing seated memory recall context failed.");
                    }
                }

                return unified.FormattedInstructionsBlock;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Unified IBrainMemory turn preload skipped; falling back to direct memory grains.");
            }
        }

        var packTask = TryRecallPackAsync(userMessage, activeScope, ct);
        var personalTask = TryBuildPersonalTurnContextAsync(userMessage, ct);
        var sliceTask = TryReadUserSliceAsync(activeScope, ct);
        await Task.WhenAll(packTask, personalTask, sliceTask).ConfigureAwait(true);

        var pack = await packTask.ConfigureAwait(true);
        var personalCtx = await personalTask.ConfigureAwait(true);
        var userSliceText = await sliceTask.ConfigureAwait(true);

        var projected = MemoryContextProjector.Project(pack, personalCtx, userSliceText, limit: 8);

        if (explicitRecallContextKey is not null
            && projected.RecalledLines.Length > 0
            && Context.ClassOf("agent-context") is not null)
        {
            try
            {
                var ctx = Brain.Get<IAgentContext>(ConversationSupport.NormalizeContextNeuronId(Id.Brain, explicitRecallContextKey));
                await ctx.Set(new ContextEntry("recall", string.Join('\n', projected.RecalledLines), [], [])).WaitAsync(ct).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Writing seated memory recall context failed.");
            }
        }

        recallSpan?.SetTag("memory.recall_lines", projected.RecalledLines.Length);
        recallSpan?.SetTag("memory.owner_rules", projected.StandingRules.Length);
        return projected.FormattedInstructionsBlock;
    }

    private async Task<MemoryRecallPack?> TryRecallPackAsync(string userMessage, string activeScope, CancellationToken ct)
    {
        try
        {
            var scopes = MemoryContextProjector.ReadScopes(activeScope);
            if (scopes.Length <= 1)
            {
                return await Brain.Get<IMemory>(activeScope)
                    .RecallPack(userMessage, activeScope: activeScope, limit: 8)
                    .WaitAsync(ct)
                    .ConfigureAwait(true);
            }

            var tasks = scopes.Select(scope => Brain.Get<IMemory>(scope).RecallPack(userMessage, activeScope: activeScope, limit: 8).WaitAsync(ct)).ToArray();
            await Task.WhenAll(tasks).ConfigureAwait(true);
            var rules = new List<MemoryNote>();
            var items = new List<MemoryRecallHit>();
            var seenRules = new HashSet<string>(StringComparer.Ordinal);
            var seenItems = new HashSet<string>(StringComparer.Ordinal);
            foreach (var task in tasks)
            {
                var part = await task.ConfigureAwait(true);
                foreach (var rule in part.OwnerRules)
                {
                    if (seenRules.Add($"{rule.Scope}#{rule.Id}")) { rules.Add(rule); }
                }
                foreach (var hit in part.RecalledItems)
                {
                    if (seenItems.Add(hit.Id)) { items.Add(hit); }
                }
            }

            return new MemoryRecallPack(
                [.. rules.OrderByDescending(static r => r.Importance).Take(8)],
                [.. items.OrderByDescending(static i => i.Score).Take(8)]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Memory recall skipped during turn setup.");
            return null;
        }
    }

    private async Task<PersonalTurnContext?> TryBuildPersonalTurnContextAsync(string userMessage, CancellationToken ct)
    {
        if (Context.ClassOf("ai.personal-memory") is null) { return null; }
        try
        {
            return await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey)
                .BuildTurnContext(userMessage, limit: 8, ct: ct)
                .WaitAsync(ct)
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Unified Qdrant/RelateDB pre-turn recall skipped during turn setup.");
            return null;
        }
    }

    private async Task<string?> TryReadUserSliceAsync(string activeScope, CancellationToken ct)
    {
        if (Context.ClassOf(IWorkingMemory.NeuronType) is null) { return null; }
        try
        {
            var companionKey = IntoChat.OS.Modules.AI.Memory.MemoryScope.TryParseKey(activeScope, out var scope) && scope.IsAgentAssignable ? activeScope : IWorkingMemory.DefaultKey;
            var slice = await Brain.Get<IWorkingMemory>(companionKey)
                .GetSlice(WorkingMemorySliceKind.User)
                .WaitAsync(ct)
                .ConfigureAwait(true);
            return slice?.Content;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "WorkingMemory User slice read skipped during turn setup.");
            return null;
        }
    }

    private static string NormalizeContextKey(string key, string brainId)
    {
        var trimmed = key.Trim().TrimStart('/');
        var prefix = brainId + "/";
        return trimmed.StartsWith(prefix, StringComparison.Ordinal) ? trimmed[prefix.Length..] : trimmed;
    }

    private static ModelSelection? ResolveTurnModel(string? explicitModelId, ModelSelection? seatedModel)
    {
        if (!string.IsNullOrWhiteSpace(explicitModelId))
        {
            var trimmed = explicitModelId.Trim();
            return seatedModel is null ? new ModelSelection(trimmed) : seatedModel with { Model = trimmed };
        }

        return seatedModel;
    }

    private static string BuildInstructions(string handle, AgentDefinition? seated, string ownerRulesBlock, string codebaseBlock)
    {
        var basePrompt = !string.IsNullOrWhiteSpace(seated?.Instructions)
            ? seated.Instructions.Trim()
            : """
              You are @__HANDLE__, the helpful reactive assistant of IntoChat OS.
              When asked to inspect, create, or modify a live C# skill, behavior, or micro-app at runtime, call `workspace_skill_read` (you can read `"ino/ino-router"` to see a working example) and `workspace_skill_evolve`.
              Behavior scripts are top-level C# statements (`Brain`, `ct`, `DigitalBrain.UI`, and `static IntoChat.OS.UI.Kit` are ambient globals; do NOT wrap in a class or declare `ct`/`Brain` yourself):
              ```csharp
              await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct))
              {
                  if (ev.Signal.Text.Trim() == "/ping")
                  {
                      var conv = Brain.Get<IConversation>(IConversation.KeyOf(ev.Signal.Id));
                      await conv.PostReply("ino", "pong", ct: ct);
                  }
              }
              ```
              First-party IntoChat OS UI Kit conventions (`IntoChat.OS.UI.Kit` & `this.Controls()` / `ScreenControlKit`):
              - Use `SoftButton` (`ButtonVariant.Soft`) for secondary section actions, `DangerPrimaryButton` (`ButtonVariant.DangerPrimary`) inside destructive confirmations, `.Size(ControlSize.Sm/Md/Lg)`, and `.Shortcut("⌘K")` / `KeyCap("⌘K")` for hotkeys.
              - Use `InlineSaveField(label, placeholder, state, saveLabel)` for single-field text+save (`idle` -> `dirty` -> `saving` -> `saved`), and `locked: true, lockedReason: "..."` on policy-enforced toggles (`ToggleSwitchProps` / `ui.Toggle`).
              - Express status with icons + words via `StatusChip(StatusKind.*, label)` / `StatusPill` / `StatusWord` (never color-only status dots), and `.Tabular()` for metrics/codes/timestamps (Inter only, never monospace).
              """.Replace("__HANDLE__", handle, StringComparison.Ordinal);

        var prompt = string.IsNullOrWhiteSpace(ownerRulesBlock)
            ? basePrompt
            : basePrompt + "\n\n" + ownerRulesBlock;
        return string.IsNullOrWhiteSpace(codebaseBlock) ? prompt : prompt + "\n\n" + codebaseBlock;
    }

    // The one owner of the codebase pointer is the codebase session; the turn reads its selection as a structured context entry.
    private async Task<string> LoadCodebaseBlockAsync(CancellationToken ct)
    {
        try
        {
            if (Context.ClassOf("codebase.session") is null) { return string.Empty; }
            var session = Brain.Get<IntoChat.OS.Modules.Apps.Session.ICodebaseSession>(IntoChat.OS.Modules.Apps.Session.ICodebaseSession.Key(Id.Brain));
            var state = await session.State(ct).ConfigureAwait(true);
            var selection = state.Selection;
            if (selection is null || selection.Kind == IntoChat.OS.Modules.Apps.Session.CodebaseSelectionKind.None) { return string.Empty; }
            var tasks = state.Tasks ?? [];
            var active = tasks.Where(static t => t.IsActive).Take(6).ToArray();
            var lines = new StringBuilder();
            lines.Append("Codebase session pointer:");
            lines.AppendLine();
            lines.Append("- ").AppendLine(selection.Describe());
            if (!string.IsNullOrWhiteSpace(state.Repository))
            {
                lines.Append("- Repository: ").AppendLine(state.Repository);
            }
            if (active.Length > 0)
            {
                lines.Append("- Open tasks: ");
                lines.AppendLine(string.Join("; ", active.Select(static t => $"{t.WorkId} [{t.Phase}] {t.Title} ({t.Done}/{t.Total})")));
            }
            return lines.ToString().Trim();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "The codebase session selection block was skipped for this turn.");
            return string.Empty;
        }
    }

    private static bool DoesModelSupportVision(ModelSelection? selection, ModelCatalog? catalog)
    {
        if (!string.IsNullOrWhiteSpace(selection?.Model) && KnownModels.Find(selection.Model) is { } card)
        {
            return card.Can.HasFlag(Abilities.Vision);
        }

        return catalog is not null || selection?.Model is null;
    }

    private static string FrameRoomSpeakerText(SenderIdentity sender, string text)
    {
        var framedBody = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Replace("\n", "\n  ", StringComparison.Ordinal);
        return $"[{SanitizeSpeakerToken(sender.DisplayName)} ({SanitizeSpeakerToken(sender.AccountId)})]: {framedBody}";
    }

    private static string SanitizeSpeakerToken(string value)
        => value.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("[", "", StringComparison.Ordinal)
            .Replace("]", "", StringComparison.Ordinal)
            .Trim();

    private static string NormalizeConversationKey(string conversationKey, BrainId brain)
    {
        var trimmed = string.IsNullOrWhiteSpace(conversationKey) ? "conversations/main" : conversationKey.Trim();
        return trimmed.StartsWith(brain.Value + "/", StringComparison.Ordinal)
            ? trimmed
            : new NeuronId(brain, "conversation", trimmed.TrimStart('/')).FullKey();
    }

    private sealed class FixedHistoryProvider(IReadOnlyList<ChatMessage> history) : global::Microsoft.Agents.AI.ChatHistoryProvider
    {
        protected override ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(
            InvokingContext context,
            CancellationToken cancellationToken = default)
            => new(history);
    }

    private sealed class LlmContractChatClient(ILLM llm, ModelSelection? selection) : IChatClient
    {
        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var req = BuildInferenceRequest(messages, options, selection);
            var result = await llm.Generate(req, cancellationToken).ConfigureAwait(true);
            return new ChatResponse([.. result.Messages.Select(InferenceMapping.ToChatMessage)])
            {
                ModelId = result.Model ?? req.Model?.Model,
            };
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var req = BuildInferenceRequest(messages, options, selection);
            await foreach (var update in llm.GenerateStreaming(req, cancellationToken).ConfigureAwait(true))
            {
                var text = string.Concat((update.Content ?? []).OfType<AiText>().Select(static t => t.Text));
                if (text.Length > 0)
                {
                    yield return new ChatResponseUpdate(ChatRole.Assistant, text)
                    {
                        ModelId = update.Model ?? req.Model?.Model,
                    };
                }
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }

        private static InferenceRequest BuildInferenceRequest(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options,
            ModelSelection? fallbackSelection)
        {
            var aiMessages = new List<AiMessage>();
            if (!string.IsNullOrWhiteSpace(options?.Instructions))
            {
                aiMessages.Add(new AiMessage("system", [new AiText(options.Instructions)]));
            }

            foreach (var msg in messages)
            {
                aiMessages.Add(InferenceMapping.FromChatMessage(msg));
            }

            var model = !string.IsNullOrWhiteSpace(options?.ModelId)
                ? (fallbackSelection is null ? new ModelSelection(options.ModelId) : fallbackSelection with { Model = options.ModelId })
                : fallbackSelection;

            return new InferenceRequest([.. aiMessages], model);
        }
    }
}
