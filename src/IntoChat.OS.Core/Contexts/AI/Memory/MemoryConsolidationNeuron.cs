using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Post-turn consolidation, off the reply path. One <c>[On]</c> <see cref="TurnSettled"/> path delegates to
/// <see cref="IBrainMemory.RecordSettledTurn"/>, which writes the brain-memory episode to the agent's scope in the one
/// aggregate and the rolling daily episode to the Personal Archive once; each context owns its record, nothing is mirrored.
/// When the ResonanceField (<c>ai.resonance</c>) is not hosted this neuron still teaches the standalone single-tool
/// precedent to <see cref="IVennSystemOne"/> and runs Sleep consolidation.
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
        if (episode.Length > 0 && Context.ClassOf(IBrainMemory.NeuronType) is not null)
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
