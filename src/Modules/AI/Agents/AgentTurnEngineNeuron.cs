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
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Apps;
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
    private const int MaxModelCalls = 16;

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
            return new AgentTurnOutcome(false, ReplyMessageId: slice.Reply.EntryId.Value, Error: "Stopped by caller.");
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

        var contracts = isSharedRoom
            ? (seated?.Contracts ?? [])
            : seated?.Contracts is { Length: > 0 } seatedContracts
                ? seatedContracts
                : AppAgentContractPolicy.UniversalBaselineContracts;
        var contexts = isSharedRoom
            ? []
            : seated?.Contexts is { Length: > 0 } seatedContexts
                ? [.. seatedContexts.Concat(AppAgentContractPolicy.UniversalBaselineContexts).Select(c => NormalizeContextKey(c, Id.Brain.Value)).Distinct(StringComparer.Ordinal)]
                : AppAgentContractPolicy.UniversalBaselineContexts;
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
        var recallQuery = !string.IsNullOrWhiteSpace(request.UserMessage)
            ? request.UserMessage
            : (currentSaid is not null ? ConversationSupport.SummarizePrompt(currentSaid.Text, currentSaid.Attachments) : string.Empty);
        if (!isSharedRoom)
        {
            var seatedCtxCount = seated?.Contexts?.Length ?? 0;
            var explicitRecallCtx = seated?.Contexts?.FirstOrDefault(c =>
                c.EndsWith("memory.recall", StringComparison.Ordinal)
                && (!string.Equals(c, "context/memory.recall", StringComparison.Ordinal) || seatedCtxCount <= 2));
            var memoryTask = LoadMemoryBlockAsync(recallQuery, explicitRecallCtx, ct);
            var fastPathTask = TryResolveSystemOneHintAsync(recallQuery);
            await Task.WhenAll(memoryTask, fastPathTask).ConfigureAwait(true);
            ownerRulesBlock = await memoryTask.ConfigureAwait(true);
            fastPathHint = await fastPathTask.ConfigureAwait(true);
        }

        var instructions = BuildInstructions(handle, seated, ownerRulesBlock);

        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _activeTurns[replyHandle.ReplyId] = turnCts;
        var turnCt = turnCts.Token;
        string? singleTool = null;
        string? actualModelId = resolvedModel?.Model;
        string? failureError = null;
        var streamedAny = false;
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

            var resonanceCoordinator = scopedServices?.GetService<BrainResonanceCoordinator>();
            var memoryEmbedder = scopedServices?.GetService<IMemoryEmbedder>();
            var casStore = scopedServices?.GetService<DigitalBrain.State.IBrainCasStore>();

            // 1. Sovereign Node GI System-1 Perception + Fast Path Gate (< 15 ms, 0 LLM tokens!)
            if (!isSharedRoom && resonanceCoordinator is not null && !string.IsNullOrWhiteSpace(recallQuery))
            {
                var extraAttachmentSeeds = await HashAttachmentsIntoCasSeedsAsync(currentSaid, attachmentStore, casStore, turnCt).ConfigureAwait(true);

                // Immediate 1-turn user inhibitory override ("never deploy on Fridays; override previous rule")
                if (BrainResonanceCoordinator.IsExplicitUserOverride(recallQuery))
                {
                    var overrideVec = memoryEmbedder is not null
                        ? await memoryEmbedder.EmbedAsync(recallQuery, turnCt).ConfigureAwait(true)
                        : HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery);
                    await resonanceCoordinator.RecordSystemTwoEpisodeAsync(
                        Id.Brain,
                        replyHandle.ReplyId,
                        recallQuery,
                        "Applied standing inhibitory override.",
                        [],
                        overrideVec,
                        modality: currentSaid?.Attachments is { Length: > 0 } ? "multimodal" : "chat",
                        environmentAnchor: conversationKey,
                        ct: turnCt).ConfigureAwait(true);
                }
                else
                {
                    // Zero-network local deterministic compass first so Tier-0 System-1 hits execute in < 15 ms with 0 remote API calls!
                    float[][] compassVectors = [HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery)];
                    var nowUnixMs = (scopedServices?.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds();
                    var ctxRay = new DigitalBrain.Graph.ContextNode(
                        $"ctx:{replyHandle.ReplyId}",
                        nowUnixMs,
                        currentSaid?.Attachments is { Length: > 0 } ? "multimodal" : "chat",
                        conversationKey);

                    var gateDecision = await resonanceCoordinator.TryResolveSystemOneTurnAsync(
                        Id.Brain,
                        recallQuery,
                        compassVectors,
                        ctxRay,
                        extraAttachmentSeeds,
                        turnCt).ConfigureAwait(true);

                    if (!gateDecision.HitFastPath && memoryEmbedder is not null)
                    {
                        var remoteCompasses = (await memoryEmbedder.EmbedParallelCompassesAsync(recallQuery, turnCt).ConfigureAwait(true))
                            .Select(static c => c.Vector)
                            .ToArray();
                        if (remoteCompasses.Length > 0)
                        {
                            gateDecision = await resonanceCoordinator.TryResolveSystemOneTurnAsync(
                                Id.Brain,
                                recallQuery,
                                remoteCompasses,
                                ctxRay,
                                extraAttachmentSeeds,
                                turnCt).ConfigureAwait(true);
                        }
                    }

                    if (gateDecision.HitFastPath)
                    {
                        var fastSucceeded = await TryExecuteSystemOneFastPathAsync(
                            gateDecision,
                            scopedServices,
                            edge,
                            capturedCaller,
                            conversation,
                            conversationKey,
                            replyHandle.ReplyId,
                            contracts,
                            seated,
                            turnCt).ConfigureAwait(true);

                        if (fastSucceeded.Executed)
                        {
                            streamedAny = true;
                            actualModelId = $"gi-system1:{gateDecision.WinningRuleId}";
                            if (gateDecision.PlannedCalls.Count == 1)
                            {
                                singleTool = gateDecision.PlannedCalls[0].ToolOrContractName;
                            }

                            await conversation.CompleteReply(replyHandle.ReplyId, cards: null, singleTool: singleTool, ct: ct, modelId: actualModelId).ConfigureAwait(true);
                            return new AgentTurnOutcome(true, ReplyMessageId: replyHandle.EntryId.Value);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(gateDecision.ResonantPlaybookBlock))
                    {
                        instructions = string.IsNullOrWhiteSpace(instructions)
                            ? gateDecision.ResonantPlaybookBlock
                            : instructions + "\n\n" + gateDecision.ResonantPlaybookBlock;
                    }

                    if (fastPathHint is null && gateDecision.PreferredToolHints is { Length: > 0 } pbTools)
                    {
                        fastPathHint = new SystemOneHint(pbTools[0], 0.94);
                    }
                }
            }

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
                    Contracts: isSharedRoom ? [] : contracts,
                    Contexts: contexts,
                    Model: resolvedModel,
                    Options: null,
                    MaxModelCalls: MaxModelCalls,
                    Streaming: true)
                {
                    AgentName = handle,
                    IncludeComponentOperations = !isSharedRoom && (seated?.IncludeComponentOperations ?? true),
                    MemoryScopeKey = isSharedRoom ? null : (seated?.MemoryScopeKey ?? $"memory/bots/{handle.ToLowerInvariant()}"),
                    PreferredContracts = isSharedRoom ? null : seated?.PreferredContracts,
                    FastPath = fastPathHint,
                    OnCompactionSummary = onCompactionSummary,
                };

                var loop = new AgentTurnLoop(
                    scopedServices!,
                    logger: loggerFactory?.CreateLogger<AgentTurnLoop>(),
                    loggerFactory: loggerFactory);
                var completedTools = new List<string>();
                var pendingToolArgsById = new Dictionary<string, (string Name, string Args)>(StringComparer.Ordinal);
                var recordedToolTraces = new List<(string ToolName, string ArgumentsJson, string ResultJson)>();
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
                    streamedAny = true;
                    await conversation.StreamDelta(replyHandle.ReplyId, batch, turnCt).ConfigureAwait(true);
                }

                await using var enumerator = loop.Run(plan, turnCt).GetAsyncEnumerator(turnCt);
                while (true)
                {
                    bool moved;
                    using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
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
                            pendingToolArgsById[toolStarted.CallId] = (toolStarted.Name, toolStarted.Arguments);
                            await conversation.RecordToolCall(replyHandle.ReplyId, toolStarted.CallId, toolStarted.Name, toolStarted.Arguments, turnCt).ConfigureAwait(true);
                            break;
                        case AgentTurnEvent.ToolCompleted toolCompleted:
                            await FlushDeltasAsync().ConfigureAwait(true);
                            completedTools.Add(toolCompleted.Name);
                            var startedArgs = pendingToolArgsById.TryGetValue(toolCompleted.CallId, out var st) ? st.Args : "{}";
                            recordedToolTraces.Add((toolCompleted.Name, startedArgs, toolCompleted.Result));
                            await conversation.RecordToolResult(replyHandle.ReplyId, toolCompleted.CallId, toolCompleted.Name, toolCompleted.Result, ok: true, turnCt).ConfigureAwait(true);
                            break;
                        case AgentTurnEvent.ToolFailed toolFailed:
                            await FlushDeltasAsync().ConfigureAwait(true);
                            await conversation.RecordToolResult(replyHandle.ReplyId, toolFailed.CallId, toolFailed.Name, toolFailed.Message, ok: false, turnCt).ConfigureAwait(true);
                            break;
                        case AgentTurnEvent.Completed:
                        case AgentTurnEvent.Finished:
                            await FlushDeltasAsync().ConfigureAwait(true);
                            break;
                        case AgentTurnEvent.TurnFailed { Cancelled: true }:
                            await FlushDeltasAsync().ConfigureAwait(true);
                            cancelledByStop = true;
                            break;
                        case AgentTurnEvent.TurnFailed failed:
                            await FlushDeltasAsync().ConfigureAwait(true);
                            failureError = failed.Message;
                            if (!streamedAny && !turnCt.IsCancellationRequested)
                            {
                                await conversation.StreamDelta(replyHandle.ReplyId, $"⚠️ {failed.Message}", turnCt).ConfigureAwait(true);
                            }
                            break;
                    }
                }

                await FlushDeltasAsync().ConfigureAwait(true);
                if (completedTools.Count == 1)
                {
                    singleTool = completedTools[0];
                }

                // 2. Scaffold Graph B synapses & counterfactual episode trace from settled System-2 teacher execution!
                if (!isSharedRoom && failureError is null && !cancelledByStop && resonanceCoordinator is not null && !string.IsNullOrWhiteSpace(recallQuery))
                {
                    var epVec = memoryEmbedder is not null
                        ? await memoryEmbedder.EmbedAsync(recallQuery, turnCt).ConfigureAwait(true)
                        : HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery);
                    await resonanceCoordinator.RecordSystemTwoEpisodeAsync(
                        Id.Brain,
                        replyHandle.ReplyId,
                        recallQuery,
                        fullReplyAccum.ToString(),
                        recordedToolTraces,
                        epVec,
                        modality: currentSaid?.Attachments is { Length: > 0 } ? "multimodal" : "chat",
                        environmentAnchor: conversationKey,
                        ct: turnCt).ConfigureAwait(true);
                }
            }
            else
            {
                // Minimal TestOS fallback when tests bind a fake [Neuron("ai.llm")] without ModelCatalog in DI:
                // adapt ILLM directly into ChatClientAgent so 100% of turns run through Microsoft.Agents.AI without ILLM.StreamTurn.
                var llm = Brain.Get<ILLM>();
                using var llmAdapter = new LlmContractChatClient(llm, resolvedModel);
                var historyMessages = new List<ChatMessage>(transcript.Length + 1);
                if (!string.IsNullOrWhiteSpace(windowSummary))
                {
                    historyMessages.Add(new(ChatRole.System, "Earlier conversation summary:\n" + windowSummary.Trim()));
                }
                historyMessages.AddRange(transcript.Select(InferenceMapping.ToChatMessage));

                var agent = new global::Microsoft.Agents.AI.ChatClientAgent(
                    llmAdapter,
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
                    },
                    loggerFactory);

                using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
                {
                    var session = await agent.CreateSessionAsync(turnCt).ConfigureAwait(true);
                    await foreach (var update in agent.RunStreamingAsync([InferenceMapping.ToChatMessage(inputMessage)], session, cancellationToken: turnCt).ConfigureAwait(true))
                    {
                        if (!string.IsNullOrEmpty(update.Text))
                        {
                            streamedAny = true;
                            await conversation.StreamDelta(replyHandle.ReplyId, update.Text, turnCt).ConfigureAwait(true);
                        }
                    }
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
            failureError = ex.Message;
            _logger.LogWarning(ex, "AgentTurnEngineNeuron turn failed for {ConversationKey}.", conversationKey);
            if (!streamedAny)
            {
                await conversation.StreamDelta(replyHandle.ReplyId, $"⚠️ {ex.Message}", ct).ConfigureAwait(true);
            }
        }
        finally
        {
            _activeTurns.TryRemove(replyHandle.ReplyId, out _);
        }

        if (cancelledByStop)
        {
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: "Stopped by caller.");
        }

        if (failureError is not null)
        {
            await conversation.FailReply(replyHandle.ReplyId, failureError, ct).ConfigureAwait(true);
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: failureError);
        }

        await conversation.CompleteReply(replyHandle.ReplyId, cards: null, singleTool: singleTool, ct: ct, modelId: actualModelId).ConfigureAwait(true);
        return new AgentTurnOutcome(true, ReplyMessageId: replyHandle.EntryId.Value);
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

    private async Task<string> LoadMemoryBlockAsync(string userMessage, string? explicitRecallContextKey, CancellationToken ct)
    {
        using var recallSpan = MemoryTelemetry.Source.StartActivity("memory.turn.preload");
        recallSpan?.SetTag("brain.id", Id.Brain.Value);

        if (Context.ClassOf(IBrainMemory.NeuronType) is not null)
        {
            try
            {
                var unified = await Brain.Get<IBrainMemory>(IBrainMemory.DefaultKey)
                    .AssembleTurnPack(userMessage, activeScope: "owner", limit: 8, ct: ct)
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

        var packTask = TryRecallPackAsync(userMessage, ct);
        var personalTask = TryBuildPersonalTurnContextAsync(userMessage, ct);
        var sliceTask = TryReadUserSliceAsync(ct);
        await Task.WhenAll(packTask, personalTask, sliceTask).ConfigureAwait(true);

        var pack = await packTask.ConfigureAwait(true);
        var personalCtx = await personalTask.ConfigureAwait(true);
        var userSliceText = await sliceTask.ConfigureAwait(true);

        var recallLines = new List<string>();
        if (pack?.RecalledItems is { Length: > 0 } legacyItems)
        {
            foreach (var hit in legacyItems)
            {
                if (!string.IsNullOrWhiteSpace(hit.Text))
                {
                    recallLines.Add("- " + hit.Text.Trim());
                }
            }
        }
        if (personalCtx?.GraphContextLines is { Length: > 0 } graphLines)
        {
            foreach (var line in graphLines)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    recallLines.Add("- [Graph] " + line.Trim());
                }
            }
        }
        if (personalCtx?.EpisodicHits is { Length: > 0 } epHits)
        {
            foreach (var hit in epHits)
            {
                var datePrefix = hit.OccurredAt is { } ts ? $"[{ts:yyyy-MM-dd HH:mm}] " : string.Empty;
                var idTag = !string.IsNullOrWhiteSpace(hit.MemoryId) ? $" (memoryId={hit.MemoryId})" : string.Empty;
                var line = $"- {datePrefix}[{hit.Kind}{idTag}] {hit.Title}: {hit.Snippet}".Trim();
                if (!recallLines.Contains(line, StringComparer.Ordinal))
                {
                    recallLines.Add(line);
                }
            }
        }

        var sb = new StringBuilder();
        if (pack?.OwnerRules is { Length: > 0 } ownerRules)
        {
            sb.AppendLine("Standing owner rules (always follow):");
            foreach (var rule in ownerRules)
            {
                if (!string.IsNullOrWhiteSpace(rule.Body))
                {
                    sb.Append("- ").AppendLine(rule.Body.Trim());
                }
            }
        }

        var combinedPrefs = new List<string>();
        if (!string.IsNullOrWhiteSpace(userSliceText))
        {
            combinedPrefs.AddRange(userSliceText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        if (personalCtx?.LearnedPreferences is { Length: > 0 } graphPrefs)
        {
            foreach (var p in graphPrefs)
            {
                if (!combinedPrefs.Any(existing => existing.Contains(p, StringComparison.OrdinalIgnoreCase)))
                {
                    combinedPrefs.Add("- " + p);
                }
            }
        }
        if (combinedPrefs.Count > 0)
        {
            if (sb.Length > 0) { sb.AppendLine(); }
            sb.AppendLine("Learned owner profile & preferences:");
            foreach (var pref in combinedPrefs.Take(12))
            {
                sb.AppendLine(pref.StartsWith('-') ? pref : "- " + pref);
            }
        }

        if (recallLines.Count > 0)
        {
            if (explicitRecallContextKey is not null && Context.ClassOf("agent-context") is not null)
            {
                try
                {
                    var ctx = Brain.Get<IAgentContext>(ConversationSupport.NormalizeContextNeuronId(Id.Brain, explicitRecallContextKey));
                    await ctx.Set(new ContextEntry("recall", string.Join('\n', recallLines), [], [])).WaitAsync(ct).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "Writing seated memory recall context failed.");
                }
            }

            if (sb.Length > 0) { sb.AppendLine(); }
            sb.AppendLine("Relevant personal memory (conversations, calls, meetings):");
            foreach (var line in recallLines.Take(8))
            {
                sb.AppendLine(line);
            }
        }

        recallSpan?.SetTag("memory.recall_lines", recallLines.Count);
        recallSpan?.SetTag("memory.owner_rules", pack?.OwnerRules.Length ?? 0);
        return sb.ToString().Trim();
    }

    private async Task<MemoryRecallPack?> TryRecallPackAsync(string userMessage, CancellationToken ct)
    {
        try
        {
            return await Brain.Get<IMemory>(IMemory.DefaultKey)
                .RecallPack(userMessage, activeScope: "owner", limit: 8)
                .WaitAsync(ct)
                .ConfigureAwait(true);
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

    private async Task<string?> TryReadUserSliceAsync(CancellationToken ct)
    {
        if (Context.ClassOf(IWorkingMemory.NeuronType) is null) { return null; }
        try
        {
            var slice = await Brain.Get<IWorkingMemory>(IWorkingMemory.DefaultKey)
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

    private async Task<List<(string NodeId, float Activation)>> HashAttachmentsIntoCasSeedsAsync(
        Said? currentSaid,
        FileAttachmentStore? attachmentStore,
        DigitalBrain.State.IBrainCasStore? casStore,
        CancellationToken ct)
    {
        var seeds = new List<(string, float)>();
        if (currentSaid?.Attachments is not { Length: > 0 } attachments || attachmentStore is null)
        {
            return seeds;
        }

        foreach (var att in attachments)
        {
            var stored = await attachmentStore.TryReadAsync(Id.Brain, att.Id, ct).ConfigureAwait(true);
            if (stored is null || stored.Bytes.Length == 0)
            {
                continue;
            }

            var shaHex = casStore is not null
                ? await casStore.PutContentAsync(Id.Brain, stored.Bytes, ct).ConfigureAwait(true)
                : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stored.Bytes));

            seeds.Add(($"cas:file:{shaHex[..16]}", 0.95f));
        }

        return seeds;
    }

    private async Task<(bool Executed, string? Error)> TryExecuteSystemOneFastPathAsync(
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
            var surface = scopedServices?.GetService<DigitalBrain.Runtime.Http.Surface.NeuronSurface>();
            if (surface is null || !surface.CanObserve)
            {
                return (false, "NeuronSurface unavailable for System-1 tool execution.");
            }

            var composed = contracts.Select(surface.CurrentName).Distinct(StringComparer.Ordinal).ToArray();
            var hosted = (await surface.Contracts(ct).ConfigureAwait(true)).ToHashSet(StringComparer.Ordinal);
            composed = [.. composed.Where(hosted.Contains)];
            if (composed.Length == 0)
            {
                return (false, "No hosted contracts available for System-1 fast path.");
            }

            var restricted = await surface.Restrict(composed, ct).ConfigureAwait(true);
            Type[] contractTypes = [.. composed.Select(surface.FindContract)];
            var memoryScopeKey = seated?.MemoryScopeKey ?? "memory/bots/ino";
            var availableTools = IntoChat.OS.Modules.AI.Agents.Tools.AgentTools.For(edge, restricted, contractTypes, conversationKey, memoryScopeKey)
                .ToDictionary(static t => t.Name, StringComparer.Ordinal);

            // Verify every planned tool exists in the agent's consented contract set before executing a single call
            foreach (var planned in decision.PlannedCalls)
            {
                if (!availableTools.ContainsKey(planned.ToolOrContractName))
                {
                    return (false, $"Tool '{planned.ToolOrContractName}' is not in the seated agent's consented contracts.");
                }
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
                await conversation.RecordToolCall(replyId, callId, tool.Name, resolvedArgsJson, ct).ConfigureAwait(true);

                try
                {
                    object? toolRes;
                    using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
                    {
                        toolRes = await tool.InvokeAsync(argsDict, ct).ConfigureAwait(true);
                    }

                    var serialized = ToolJson.Serialize(toolRes);
                    completedStepOutputs.Add(BrainResonanceCoordinator.ExtractFlatJsonResultFields(serialized));
                    await conversation.RecordToolResult(replyId, callId, tool.Name, serialized, ok: true, ct).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    await conversation.RecordToolResult(replyId, callId, tool.Name, ex.Message, ok: false, ct).ConfigureAwait(true);
                    return (false, ex.Message);
                }
            }
        }

        var rawReply = string.IsNullOrWhiteSpace(decision.GroundedReplyText)
            ? "Done."
            : decision.GroundedReplyText;
        var replyText = BrainResonanceCoordinator.ResolveStepDataflowPlaceholders(rawReply, completedStepOutputs, escapeForJson: false);
        await conversation.StreamDelta(replyId, replyText, ct).ConfigureAwait(true);
        return (true, null);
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
            using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                return args;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                args[prop.Name] = prop.Value.ValueKind switch
                {
                    System.Text.Json.JsonValueKind.String => prop.Value.GetString(),
                    System.Text.Json.JsonValueKind.True => true,
                    System.Text.Json.JsonValueKind.False => false,
                    System.Text.Json.JsonValueKind.Number when prop.Value.TryGetInt64(out var l) => l,
                    System.Text.Json.JsonValueKind.Number when prop.Value.TryGetDouble(out var d) => d,
                    _ => prop.Value.Clone(),
                };
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }

        return args;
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

    private static string BuildInstructions(string handle, AgentDefinition? seated, string ownerRulesBlock)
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

        return string.IsNullOrWhiteSpace(ownerRulesBlock)
            ? basePrompt
            : basePrompt + "\n\n" + ownerRulesBlock;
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
