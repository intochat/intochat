using System.Collections.Concurrent;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Kernel Substrate turn engine neuron (<c>ai.turn-engine</c>, Option D Two-Plane OS).
/// Enforces <c>security.posture</c> interrupts, assembles all 10 agent contexts + owner rules,
/// runs the real <see cref="AgentTurnLoop"/> (or <see cref="ILLM.StreamTurn"/> when a test LLM is bound),
/// and streams replies into <see cref="IConversation"/>.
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

    public async Task<AgentTurnOutcome> ExecuteTurnAsync(AgentTurnRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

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
        var conversationKey = NormalizeConversationKey(request.ConversationKey, Id.Brain);
        var conversation = Brain.Get<IConversation>(conversationKey);

        ConversationView? view = null;
        AgentDefinition? seated = null;
        try
        {
            view = await conversation.Read().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Could not read conversation view for {ConversationKey}; continuing with empty transcript.", conversationKey);
        }

        var currentSaid = !string.IsNullOrWhiteSpace(request.MessageId)
            ? view?.Entries.OfType<Said>().LastOrDefault(s => !s.Deleted && string.Equals(s.Id.Value, request.MessageId, StringComparison.Ordinal))
            : null;
        if (!string.IsNullOrWhiteSpace(request.MessageId)
            && EntryIds.RunOf(new EntryId(request.MessageId.Trim())) is { } existingRunId)
        {
            var existingReplyId = EntryIds.Reply(existingRunId);
            if (view?.Entries.Any(e => e.Id == existingReplyId) == true)
            {
                return new AgentTurnOutcome(true, ReplyMessageId: existingReplyId.Value);
            }
        }
        if (string.IsNullOrWhiteSpace(request.UserMessage) && currentSaid?.Attachments is not { Length: > 0 })
        {
            return new AgentTurnOutcome(false, Error: "UserMessage or an attachment is required.");
        }

        try
        {
            seated = await conversation.ReadSeatedAgent(handle, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Could not read seated agent '{Handle}' for {ConversationKey}.", handle, conversationKey);
        }

        var isSharedRoom = view?.TrustPosture == ThreadTrustPosture.CrossBrainShared;
        if (isSharedRoom)
        {
            seated = SharedRoomAgentPolicy.Confine(
                seated ?? SharedRoomAgentPolicy.CreateRoomAgent(view?.Title),
                view?.Title);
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

        AiMessage[] transcript = [];
        string? windowSummary = null;
        Func<AttachmentRef, AiContent?> attachmentResolver = static _ => null;
        if (view?.Entries is { Length: > 0 } entries)
        {
            var allSaid = entries.OfType<Said>().ToList();
            if (currentSaid is not null && !allSaid.Contains(currentSaid))
            {
                allSaid.Add(currentSaid);
            }
            attachmentResolver = await ModelContext.CreateStoreResolverAsync(
                Id.Brain,
                allSaid,
                attachmentStore,
                supportsVision,
                ct).ConfigureAwait(true);

            var historyEntries = !string.IsNullOrWhiteSpace(request.MessageId)
                ? entries.Where(e => !string.Equals(e.Id.Value, request.MessageId, StringComparison.Ordinal)).ToArray()
                : entries;
            var window = ModelContext.FromEntries(historyEntries, attachmentResolver, forceSpeakerAttribution: isSharedRoom);
            transcript = window.Messages.Length <= 24 ? window.Messages : window.Messages[^24..];
            windowSummary = window.Summary;
        }

        var ownerRulesBlock = string.Empty;
        var recallQuery = !string.IsNullOrWhiteSpace(request.UserMessage)
            ? request.UserMessage
            : (currentSaid is not null ? ConversationSupport.SummarizePrompt(currentSaid.Text, currentSaid.Attachments) : string.Empty);
        if (!isSharedRoom)
        {
            transcript = await FoldSummaryIfNeededAsync(transcript, seated?.MaxHistoryMessages, contexts, ct).ConfigureAwait(true);
            ownerRulesBlock = await LoadMemoryAndPopulateContextAsync(recallQuery, contexts, ct).ConfigureAwait(true);
        }

        var instructions = BuildInstructions(handle, seated, ownerRulesBlock);

        var beforeView = view;
        var replyHandle = await conversation.BeginReply(handle, request.MessageId, ct).ConfigureAwait(true);
        if (beforeView is not null && replyHandle.Revision == beforeView.Revision)
        {
            // BeginReply returned without advancing revision because the run was pre-cancelled by Stop() before BeginReply arrived.
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: "Stopped by caller.");
        }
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
                && (scopedServices?.GetService<IChatClient>() is not null || modelInference is InferenceService);

            var edge = scopedServices!.GetService<EdgeAuthority>();
            var capturedCaller = Context.Caller;
            if (!isSharedRoom && edge is not null)
            {
                if (capturedCaller?.Actor is Actor.App { For: { } forPerson } && capturedCaller.Brain == Id.Brain)
                {
                    capturedCaller = edge.Agent(forPerson, Id.Brain, replyHandle.ReplyId);
                }
                else if (capturedCaller?.For is null)
                {
                    // The conversation neuron resolved this author from the kernel-stamped entry (a Said by a person, or
                    // the caller it admitted), and the router carried it here: the turn acts for an observed person.
                    // Always resolve the brain's verified BrainOwnerStamp first because ExternalSignIn / OAuth principals
                    // have PrincipalId ("ext-<hash>") != AccountId ("account-ext-<hash>"), whereas OriginPersonAccount
                    // carries only AccountId.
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
                        // A caller with no kernel-stamped person and a brain whose directory resolves no owner has no
                        // person behind the turn to act for; inventing one would defeat the stamped-caller check in
                        // AgentTools.Marked, which refuses a tool call that has no person.
                        var refusal = $"No person is behind this turn on brain '{Id.Brain.Value}': the caller carries no kernel-stamped person and the brain directory resolved no owner.";
                        _logger.LogWarning(ownerStampFailure, "Refusing agent turn for {ConversationKey} on brain {BrainId}: {Refusal}", conversationKey, Id.Brain.Value, refusal);
                        await conversation.FailReply(replyHandle.ReplyId, refusal, turnCt).ConfigureAwait(true);
                        return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: refusal);
                    }
                }
            }

            if (canRunTurnLoop)
            {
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
                };

                var loop = new AgentTurnLoop(
                    scopedServices!,
                    logger: loggerFactory?.CreateLogger<AgentTurnLoop>(),
                    loggerFactory: loggerFactory);
                var completedTools = new List<string>();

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
                            streamedAny = true;
                            await conversation.StreamDelta(replyHandle.ReplyId, chunk.Content, turnCt).ConfigureAwait(true);
                            break;
                        case AgentTurnEvent.ToolStarted toolStarted:
                            await conversation.RecordToolCall(replyHandle.ReplyId, toolStarted.CallId, toolStarted.Name, toolStarted.Arguments, turnCt).ConfigureAwait(true);
                            break;
                        case AgentTurnEvent.ToolCompleted toolCompleted:
                            completedTools.Add(toolCompleted.Name);
                            await conversation.RecordToolResult(replyHandle.ReplyId, toolCompleted.CallId, toolCompleted.Name, toolCompleted.Result, ok: true, turnCt).ConfigureAwait(true);
                            break;
                        case AgentTurnEvent.ToolFailed toolFailed:
                            await conversation.RecordToolResult(replyHandle.ReplyId, toolFailed.CallId, toolFailed.Name, toolFailed.Message, ok: false, turnCt).ConfigureAwait(true);
                            break;
                        case AgentTurnEvent.TurnFailed { Cancelled: true }:
                            cancelledByStop = true;
                            break;
                        case AgentTurnEvent.TurnFailed failed:
                            failureError = failed.Message;
                            if (!streamedAny && !turnCt.IsCancellationRequested)
                            {
                                await conversation.StreamDelta(replyHandle.ReplyId, $"⚠️ {failed.Message}", turnCt).ConfigureAwait(true);
                            }
                            break;
                    }
                }

                if (completedTools.Count == 1)
                {
                    singleTool = completedTools[0];
                }
            }
            else
            {
                var llm = Brain.Get<ILLM>();
                var fallbackPrompt = !string.IsNullOrWhiteSpace(request.UserMessage) ? request.UserMessage : recallQuery;
                using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
                {
                    await foreach (var delta in llm.StreamTurn(
                        fallbackPrompt,
                        instructions,
                        contracts,
                        conversationKey,
                        resolvedModel,
                        includeOpenAppOperations: !isSharedRoom,
                        turnCt).ConfigureAwait(true))
                    {
                        if (!string.IsNullOrEmpty(delta))
                        {
                            streamedAny = true;
                            await conversation.StreamDelta(replyHandle.ReplyId, delta, turnCt).ConfigureAwait(true);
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

    private async Task<AiMessage[]> FoldSummaryIfNeededAsync(AiMessage[] transcript, int? maxHistoryMessages, string[] contexts, CancellationToken ct)
    {
        if (maxHistoryMessages is not > 0 || transcript.Length <= maxHistoryMessages.Value)
        {
            return transcript;
        }

        var max = maxHistoryMessages.Value;
        var overflow = transcript[..^max];
        var kept = transcript[^max..];

        if (contexts.Contains("context/conversation.summary", StringComparer.Ordinal) && Context.ClassOf("agent-context") is not null)
        {
            try
            {
                var summaryText = "Earlier conversation summary: " + string.Join(
                    " | ",
                    overflow.Select(static m => $"{m.Role}: {string.Concat(m.Content.OfType<AiText>().Select(static t => t.Text))}"));
                var ctx = Brain.Get<IAgentContext>(ConversationSupport.NormalizeContextNeuronId(Id.Brain, "context/conversation.summary"));
                await ctx.Set(new ContextEntry("summary", summaryText, [], [])).WaitAsync(ct).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Writing conversation summary context failed.");
            }
        }

        return kept;
    }

    private async Task<string> LoadMemoryAndPopulateContextAsync(string userMessage, string[] contexts, CancellationToken ct)
    {
        using var recallSpan = MemoryTelemetry.Source.StartActivity("memory.turn.preload");
        recallSpan?.SetTag("brain.id", Id.Brain.Value);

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

        var wroteRecallContext = false;
        if (recallLines.Count > 0
            && contexts.Contains("context/memory.recall", StringComparer.Ordinal)
            && Context.ClassOf("agent-context") is not null)
        {
            try
            {
                var ctx = Brain.Get<IAgentContext>(ConversationSupport.NormalizeContextNeuronId(Id.Brain, "context/memory.recall"));
                await ctx.Set(new ContextEntry("recall", string.Join('\n', recallLines), [], [])).WaitAsync(ct).ConfigureAwait(true);
                wroteRecallContext = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Writing memory recall context failed.");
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

        // Inject episodic hits into system instructions ONLY when context/memory.recall was not active/written
        // (for example, fallback test LLMs without AgentContextNeuron), avoiding duplicate prompt injection!
        var hasTurnLoopContext = services?.GetService<ModelCatalog>() is not null
            && (services?.GetService<IChatClient>() is not null || inference is InferenceService);
        if ((!wroteRecallContext || !hasTurnLoopContext) && recallLines.Count > 0)
        {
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
              When asked to inspect, create, or modify a live C# skill or behavior at runtime, call `workspace_skill_read` (you can read `"ino/ino-router"` to see a working example) and `workspace_skill_evolve`.
              Behavior scripts are top-level C# statements (do NOT wrap in a class or declare `ct`/`Brain` yourself; `Brain` and `ct` are ambient globals, and standard DigitalBrain/Conversations/GitHub/Gmail/Work namespaces are globally imported):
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

        // When model is resolved later via catalog RoleMap (e.g. default Chat model), allow vision projection unless explicitly known non-vision;
        // AgentTurnLoop strips unsupported binary images cleanly if the final resolved model lacks Vision.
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
}
