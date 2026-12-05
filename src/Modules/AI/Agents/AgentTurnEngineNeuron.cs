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
    ILogger<AgentTurnEngineNeuron>? logger = null)
    : DigitalBrain.Neurons.Neuron, IAgentTurnEngine
{
    private const int MaxModelCalls = 16;

    private static readonly string[] DefaultInoContexts =
    [
        "context/user.profile",
        "context/working.memory",
        "context/session.journal",
        "context/conversation.summary",
        "context/conversation.inference",
        "context/apps.capabilities",
        "context/security.posture",
        "context/ui.focus",
        "context/ui.state",
        "context/memory.recall",
        "context/personal.standing",
    ];

    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeTurns = new(StringComparer.Ordinal);

    private ILogger Logger => (ILogger?)logger ?? GetLogger();

    public Task CancelTurnAsync(string replyId)
    {
        if (!string.IsNullOrWhiteSpace(replyId) && _activeTurns.TryGetValue(replyId, out var cts))
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException ex) { Logger.LogDebug(ex, "Turn cancellation source for {ReplyId} was already disposed.", replyId); }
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
        if (string.IsNullOrWhiteSpace(request.UserMessage))
        {
            return new AgentTurnOutcome(false, Error: "UserMessage is required.");
        }

        // Kernel-enforced security.posture gate: no Cortex script may bypass owner pause.
        try
        {
            var postureKey = new NeuronId(Id.Brain, "agent.context", "context/security.posture").FullKey();
            var posture = await Brain.Get<IAgentContext>(postureKey).Read().ConfigureAwait(true);
            if (posture.Entries.Any(e => e.Tags.Contains("interrupt", StringComparer.OrdinalIgnoreCase)))
            {
                return new AgentTurnOutcome(false, Error: "Agent turns are paused by security.posture interrupt.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogDebug(ex, "ai.turn-engine posture check skipped.");
        }

        var defaultAgent = (services?.GetService<ConversationDefaults>() ?? ConversationDefaults.Generic).DefaultAgentId;
        var handle = string.IsNullOrWhiteSpace(request.AgentHandle) ? defaultAgent : request.AgentHandle.Trim().TrimStart('@');
        var conversationKey = NormalizeConversationKey(request.ConversationKey, Id.Brain);
        var conversation = Brain.Get<IConversation>(conversationKey);

        ConversationView? view = null;
        AgentDefinition? seated = null;
        AiMessage[] transcript = [];
        try
        {
            view = await conversation.Read().ConfigureAwait(true);
            transcript = BuildTranscript(view.Entries, request.MessageId, view.TrustPosture == ThreadTrustPosture.CrossBrainShared);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogDebug(ex, "Could not read conversation view for {ConversationKey}; continuing with empty transcript.", conversationKey);
        }

        try
        {
            seated = await conversation.ReadSeatedAgent(handle, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogDebug(ex, "Could not read seated agent '{Handle}' for {ConversationKey}.", handle, conversationKey);
        }

        var isSharedRoom = view?.TrustPosture == ThreadTrustPosture.CrossBrainShared;
        if (isSharedRoom)
        {
            seated = SharedRoomAgentPolicy.Confine(
                seated ?? SharedRoomAgentPolicy.CreateRoomAgent(view?.Title),
                view?.Title);
            SharedRoomAgentPolicy.AssertConfined(seated);
        }

        var ownerRulesBlock = isSharedRoom
            ? string.Empty
            : await ReadOwnerRulesAsync(request.UserMessage, ct).ConfigureAwait(true);
        var instructions = BuildInstructions(handle, seated, ownerRulesBlock);
        var contracts = isSharedRoom
            ? (seated?.Contracts ?? [])
            : seated?.Contracts is { Length: > 0 } seatedContracts
                ? seatedContracts
                : AppAgentContractPolicy.UniversalBaselineContracts;
        var contexts = isSharedRoom
            ? []
            : seated?.Contexts is { Length: > 0 } seatedContexts
                ? [.. seatedContexts.Concat(DefaultInoContexts).Select(c => NormalizeContextKey(c, Id.Brain.Value)).Distinct(StringComparer.Ordinal)]
                : DefaultInoContexts;
        var resolvedModel = ResolveTurnModel(request.ModelId, seated?.Model);

        if (!isSharedRoom)
        {
            transcript = await FoldSummaryIfNeededAsync(transcript, seated?.MaxHistoryMessages, contexts, ct).ConfigureAwait(true);
            await PopulateMemoryRecallContextAsync(request.UserMessage, contexts, ct).ConfigureAwait(true);
        }

        var replyHandle = await conversation.BeginReply(handle, request.MessageId, ct).ConfigureAwait(true);
        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _activeTurns[replyHandle.ReplyId] = turnCts;
        var turnCt = turnCts.Token;
        string? singleTool = null;
        string? failureError = null;
        var streamedAny = false;
        var cancelledByStop = false;

        try
        {
            using var serviceScope = services?.CreateScope();
            var scopedServices = serviceScope?.ServiceProvider ?? services;
            var modelInference = inference ?? scopedServices?.GetService<IModelInference>();
            var canRunTurnLoop = scopedServices?.GetService<IChatClient>() is not null
                || (modelInference is InferenceService && scopedServices?.GetService<ModelCatalog>() is not null);

            if (canRunTurnLoop)
            {
                var inputSender = isSharedRoom && !string.IsNullOrWhiteSpace(request.OriginPersonAccount)
                    ? new SenderIdentity(request.OriginPersonAccount.Trim(), request.OriginPersonAccount.Trim(), SenderKind.Human)
                    : null;
                var inputText = isSharedRoom && inputSender is not null
                    ? FrameRoomSpeakerText(inputSender, request.UserMessage)
                    : request.UserMessage;
                var inputMessage = new AiMessage("user", [new AiText(inputText)]) { Sender = inputSender };
                var plan = new TurnPlan(
                    ScopeId: Id.Brain.Value,
                    Conversation: conversationKey,
                    RunId: replyHandle.ReplyId,
                    Transcript: transcript,
                    Summary: null,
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

                var edge = scopedServices!.GetService<EdgeAuthority>();
                var capturedCaller = Context.Caller;
                if (!isSharedRoom && capturedCaller?.For is null && edge is not null)
                {
                    var personAccount = !string.IsNullOrWhiteSpace(request.OriginPersonAccount)
                        ? request.OriginPersonAccount.Trim()
                        : view?.Entries.OfType<Said>().LastOrDefault(static s => !s.Deleted && s.By is Participant.Human)?.By is Participant.Human human
                            ? human.Account.Value
                            : Id.Brain.Value;
                    capturedCaller = edge.Person(personAccount, personAccount, Id.Brain);
                }

                var loop = new AgentTurnLoop(scopedServices!);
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
                        case AgentTurnEvent.TurnFailed failed:
                            failureError = failed.Message;
                            if (!streamedAny)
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
                await foreach (var delta in llm.StreamTurn(
                    request.UserMessage,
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
        catch (OperationCanceledException) when (turnCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            cancelledByStop = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failureError = ex.Message;
            Logger.LogWarning(ex, "AgentTurnEngineNeuron turn failed for {ConversationKey}.", conversationKey);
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

        await conversation.CompleteReply(replyHandle.ReplyId, cards: null, singleTool: singleTool, ct: ct).ConfigureAwait(true);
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
                Logger.LogDebug(ex, "Writing conversation summary context failed.");
            }
        }

        return kept;
    }

    private async Task PopulateMemoryRecallContextAsync(string userMessage, string[] contexts, CancellationToken ct)
    {
        if (!contexts.Contains("context/memory.recall", StringComparer.Ordinal) || Context.ClassOf("agent-context") is null)
        {
            return;
        }

        try
        {
            var pack = await Brain.Get<IMemory>(IMemory.DefaultKey)
                .RecallPack(userMessage, activeScope: "owner", limit: 8)
                .WaitAsync(ct)
                .ConfigureAwait(true);
            var lines = new List<string>();
            foreach (var hit in pack.RecalledItems)
            {
                if (!string.IsNullOrWhiteSpace(hit.Text)) { lines.Add("- " + hit.Text.Trim()); }
            }

            if (lines.Count > 0)
            {
                var ctx = Brain.Get<IAgentContext>(ConversationSupport.NormalizeContextNeuronId(Id.Brain, "context/memory.recall"));
                await ctx.Set(new ContextEntry("recall", string.Join('\n', lines), [], [])).WaitAsync(ct).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogDebug(ex, "Writing memory recall context failed.");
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

    private async Task<string> ReadOwnerRulesAsync(string userMessage, CancellationToken ct)
    {
        try
        {
            var pack = await Brain.Get<IMemory>(IMemory.DefaultKey)
                .RecallPack(userMessage, activeScope: "owner", limit: 10)
                .WaitAsync(ct)
                .ConfigureAwait(true);
            if (pack.OwnerRules is not { Length: > 0 })
            {
                return string.Empty;
            }

            var sb = new StringBuilder("Standing owner rules (always follow):\n");
            foreach (var rule in pack.OwnerRules)
            {
                if (!string.IsNullOrWhiteSpace(rule.Body))
                {
                    sb.Append("- ").AppendLine(rule.Body.Trim());
                }
            }
            return sb.ToString().Trim();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogDebug(ex, "OwnerRules recall skipped during turn setup.");
            return string.Empty;
        }
    }

    private static string BuildInstructions(string handle, AgentDefinition? seated, string ownerRulesBlock)
    {
        var basePrompt = !string.IsNullOrWhiteSpace(seated?.Instructions)
            ? seated.Instructions.Trim()
            : $"You are @{handle}, the helpful reactive assistant of IntoChat OS.";

        return string.IsNullOrWhiteSpace(ownerRulesBlock)
            ? basePrompt
            : basePrompt + "\n\n" + ownerRulesBlock;
    }

    private static AiMessage[] BuildTranscript(ConversationEntry[]? entries, string? currentMessageId, bool isSharedRoom = false)
    {
        if (entries is not { Length: > 0 })
        {
            return [];
        }

        var list = new List<AiMessage>();
        foreach (var entry in entries)
        {
            if (entry is Said said && !said.Deleted && !string.IsNullOrWhiteSpace(said.Text))
            {
                if (!string.IsNullOrWhiteSpace(currentMessageId) &&
                    string.Equals(said.Id.Value, currentMessageId, StringComparison.Ordinal))
                {
                    continue;
                }

                var role = said.By is Participant.Human ? "user" : "assistant";
                var sender = said.Sender ?? (said.By is Participant.Human human
                    ? new SenderIdentity(human.Account.Value, human.Account.Value, SenderKind.Human)
                    : null);
                var text = isSharedRoom && said.By is Participant.Human && sender is not null
                    ? FrameRoomSpeakerText(sender, said.Text)
                    : said.Text;
                list.Add(new AiMessage(role, [new AiText(text)]) { Sender = sender });
            }
        }

        const int maxRecent = 24;
        return list.Count <= maxRecent ? [.. list] : [.. list.Skip(list.Count - maxRecent)];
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
