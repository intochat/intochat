using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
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

    private ILogger Logger => (ILogger?)logger ?? GetLogger();

    [On]
    public Task On(AgentRequestRouted routed)
    {
        ArgumentNullException.ThrowIfNull(routed);
        var conversationKey = NormalizeConversationKey($"conversations/{routed.ConversationId}", Id.Brain.Value);
        return ExecuteTurnAsync(new AgentTurnRequest(routed.TargetHandle, conversationKey, routed.Text, routed.EntryId, ModelId: routed.ModelId));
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
            var posture = await Brain.Get<IAgentContext>($"{Id.Brain.Value}/context/security.posture").Read().ConfigureAwait(true);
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
        var conversationKey = NormalizeConversationKey(request.ConversationKey, Id.Brain.Value);
        var conversation = Brain.Get<IConversation>(conversationKey);

        ConversationView? view = null;
        AgentDefinition? seated = null;
        AiMessage[] transcript = [];
        try
        {
            view = await conversation.Read().ConfigureAwait(true);
            transcript = BuildTranscript(view.Entries, request.MessageId);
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
        var contracts = seated?.Contracts is { Length: > 0 } seatedContracts
            ? seatedContracts
            : AppAgentContractPolicy.UniversalBaselineContracts;
        var contexts = isSharedRoom
            ? []
            : seated?.Contexts is { Length: > 0 } seatedContexts
                ? [.. seatedContexts.Concat(DefaultInoContexts).Distinct(StringComparer.Ordinal)]
                : DefaultInoContexts;
        var resolvedModel = ResolveTurnModel(request.ModelId, seated?.Model);

        var replyHandle = await conversation.BeginReply(handle, request.MessageId, ct).ConfigureAwait(true);
        string? singleTool = null;
        string? failureError = null;
        var streamedAny = false;

        try
        {
            using var serviceScope = services?.CreateScope();
            var scopedServices = serviceScope?.ServiceProvider ?? services;
            var modelInference = inference ?? scopedServices?.GetService<IModelInference>();
            var canRunTurnLoop = modelInference is InferenceService
                && scopedServices?.GetService<ModelCatalog>() is not null;

            if (canRunTurnLoop)
            {
                var plan = new TurnPlan(
                    ScopeId: Id.Brain.Value,
                    Conversation: conversationKey,
                    RunId: replyHandle.ReplyId,
                    Transcript: transcript,
                    Summary: null,
                    Input: new AiMessage("user", [new AiText(request.UserMessage)]),
                    Instructions: instructions,
                    Contracts: contracts,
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
                var loop = new AgentTurnLoop(scopedServices!);
                var completedTools = new List<string>();

                await using var enumerator = loop.Run(plan, ct).GetAsyncEnumerator(ct);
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
                            await conversation.StreamDelta(replyHandle.ReplyId, chunk.Content, ct).ConfigureAwait(true);
                            break;
                        case AgentTurnEvent.ToolCompleted toolCompleted:
                            completedTools.Add(toolCompleted.Name);
                            break;
                        case AgentTurnEvent.TurnFailed failed:
                            failureError = failed.Message;
                            if (!streamedAny)
                            {
                                await conversation.StreamDelta(replyHandle.ReplyId, $"⚠️ {failed.Message}", ct).ConfigureAwait(true);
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
                    ct).ConfigureAwait(true))
                {
                    if (!string.IsNullOrEmpty(delta))
                    {
                        streamedAny = true;
                        await conversation.StreamDelta(replyHandle.ReplyId, delta, ct).ConfigureAwait(true);
                    }
                }
            }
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

        await conversation.CompleteReply(replyHandle.ReplyId, cards: null, singleTool: singleTool, ct: ct).ConfigureAwait(true);
        return failureError is null
            ? new AgentTurnOutcome(true, ReplyMessageId: replyHandle.EntryId.Value)
            : new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: failureError);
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

    private static AiMessage[] BuildTranscript(ConversationEntry[]? entries, string? currentMessageId)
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
                list.Add(new AiMessage(role, [new AiText(said.Text)]));
            }
        }

        const int maxRecent = 24;
        return list.Count <= maxRecent ? [.. list] : [.. list.Skip(list.Count - maxRecent)];
    }

    private static string NormalizeConversationKey(string conversationKey, string brainId)
    {
        var trimmed = string.IsNullOrWhiteSpace(conversationKey) ? "conversations/main" : conversationKey.Trim();
        return trimmed.StartsWith(brainId + "/", StringComparison.Ordinal)
            ? trimmed
            : $"{brainId}/{trimmed.TrimStart('/')}";
    }
}
