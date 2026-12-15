using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Post-turn consolidation, off the reply path: a settled owner-trusted turn becomes a content-addressed episode in the agent's
/// own scope and in its squad room's shared scope, and a turn that one tool resolved becomes a System-1 precedent
/// (<see cref="ToolPrecedentsKey"/>) the pre-turn fast path reads. The baseline <c>memory</c> scope is written only by tools.
/// </summary>
[Neuron(NeuronType)]
[Reacts(typeof(IConversation), typeof(TurnSettled))]
internal sealed class MemoryConsolidationNeuron(
    Resonance.BrainResonanceCoordinator? resonance = null,
    IMemoryEmbedder? embedder = null,
    ILogger<MemoryConsolidationNeuron>? logger = null) : Neuron
{
    internal const string NeuronType = "ai.memory.consolidator";
    internal const string ToolPrecedentsKey = "tools";
    internal const string ToolPrecedentDomain = "turn.tool";

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<MemoryConsolidationNeuron>.Instance;

    [On]
    public async Task On(TurnSettled settled)
    {
        ArgumentNullException.ThrowIfNull(settled);
        var episode = Episode(settled.UserText, settled.Reply);
        if (episode.Length > 0)
        {
            if (Context.ClassOf(IBrainMemory.NeuronType) is not null)
            {
                try
                {
                    await Brain.Get<IBrainMemory>(IBrainMemory.DefaultKey)
                        .RecordSettledTurn(
                            settled.ConversationId,
                            settled.RunId,
                            settled.AgentId,
                            settled.UserText,
                            settled.Reply,
                            settled.MemoryScopeKey,
                            settled.SquadScopeKey);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    _logger.LogDebug(error, "Unified IBrainMemory consolidation skipped for turn {RunId}; falling back.", settled.RunId);
                }
            }
            else
            {
                if (MemoryScopes.IsAgentAssignable(settled.MemoryScopeKey))
                {
                    await CaptureAsync(settled.MemoryScopeKey!, settled.AgentId, episode);
                }

                if (MemoryScopes.TryParse(settled.SquadScopeKey, out var kind, out _) && kind == MemoryScopeKind.SquadShared)
                {
                    await CaptureAsync(settled.SquadScopeKey!, settled.AgentId, episode);
                }

                await CapturePersonalEpisodeAsync(settled);
            }
        }

        // When ResonanceFieldNeuron (ai.resonance) is hosted, its own [On] TurnSettled handler folds single-tool precedents
        // into Graph B and runs Sleep consolidation under single-writer Orleans grain ownership. Keep VennSystemOne + direct
        // coordinator fallback only when ai.resonance is not hosted (e.g. standalone memory unit tests).
        if (Context.ClassOf("ai.resonance") is null)
        {
            if (!string.IsNullOrWhiteSpace(settled.SingleTool) && !string.IsNullOrWhiteSpace(settled.UserText))
            {
                try
                {
                    await Brain.Get<IVennSystemOne>(ToolPrecedentsKey)
                        .LearnFromText(ToolPrecedentDomain, settled.UserText, settled.SingleTool.Trim());
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    _logger.LogWarning(error, "System-1 precedent for turn {RunId} could not be learned.", settled.RunId);
                }
            }

            if (resonance is not null && !string.IsNullOrWhiteSpace(settled.UserText))
            {
                try
                {
                    var mind = resonance.HostFor(Id.Brain);
                    var arena = await mind.ArenaFor(Id.Brain).ConfigureAwait(true);
                    if (arena.PendingDeltaEdgeCount >= 24)
                    {
                        _ = await mind.RunSleepConsolidationAsync(Id.Brain).ConfigureAwait(true);
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    _logger.LogDebug(error, "Background Resonance Sleep consolidation skipped for turn {RunId}.", settled.RunId);
                }
            }
        }
        _ = embedder;
    }

    private async Task CapturePersonalEpisodeAsync(TurnSettled settled)
    {
        if (Context.ClassOf("ai.personal-memory") is null) { return; }
        try
        {
            var now = Context.Time.GetUtcNow();
            var ownerName = Id.Brain.Value;
            var agentName = string.IsNullOrWhiteSpace(settled.AgentId) ? "assistant" : settled.AgentId.Trim();
            var chunks = new List<MemoryTurnChunkInput>(2);
            if (!string.IsNullOrWhiteSpace(settled.UserText))
            {
                chunks.Add(new MemoryTurnChunkInput($"turn-u-{settled.RunId}", ownerName, ownerName, IsOwner: true, settled.UserText.Trim(), now));
            }
            if (!string.IsNullOrWhiteSpace(settled.Reply))
            {
                chunks.Add(new MemoryTurnChunkInput($"turn-a-{settled.RunId}", agentName, agentName, IsOwner: false, settled.Reply.Trim(), now));
            }
            if (chunks.Count == 0) { return; }

            var dailyEpisodeId = $"daily-{settled.ConversationId}-{now:yyyy-MM-dd}";
            await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey)
                .RecordEpisode(new MemoryEpisodeInput(
                    EpisodeId: dailyEpisodeId,
                    ConversationId: settled.ConversationId,
                    Kind: MemorySourceKind.AssistantChat,
                    Trust: MemoryTrustLevel.OwnerDirect,
                    Title: $"Chat with {agentName} ({now:yyyy-MM-dd})",
                    StartedAt: now,
                    EndedAt: now,
                    Participants: [ownerName, agentName],
                    Chunks: [.. chunks]));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Unified Qdrant/RelateDB consolidation skipped for turn {RunId}.", settled.RunId);
        }
    }

    private async Task CaptureAsync(string scope, string agentId, string summary)
    {
        try
        {
            await Brain.Get<IMemory>(scope)
                .CaptureEpisode(string.IsNullOrWhiteSpace(agentId) ? "agent" : agentId.Trim(), summary, importance: 6);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning(error, "Episode could not be consolidated into {Scope}.", scope);
        }
    }

    internal static string Episode(string? userText, string? reply)
    {
        var prompt = userText?.Trim() ?? string.Empty;
        var answer = reply?.Trim() ?? string.Empty;
        if (prompt.Length == 0 && answer.Length == 0)
        {
            return string.Empty;
        }

        return prompt.Length > 0 && answer.Length > 0
            ? $"User: {Clip(prompt, 400)} | Reply: {Clip(answer, 400)}"
            : Clip(prompt.Length > 0 ? prompt : answer, 600);
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max];
}
