using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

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
            await Brain.Get<IBrainMemory>(IBrainMemory.DefaultKey).RecordSettledTurn(
                settled.ConversationId, settled.RunId, settled.AgentId, settled.UserText, settled.Reply, settled.MemoryScopeKey, settled.SquadScopeKey);
        }

        if (Context.ClassOf("ai.resonance") is null)
        {
            await RunFallbackConsolidationAsync(settled);
        }
        _ = embedder;
    }

    internal static string Episode(string? userText, string? reply)
    {
        var prompt = userText?.Trim() ?? string.Empty;
        var answer = reply?.Trim() ?? string.Empty;
        if (prompt.Length == 0 && answer.Length == 0) { return string.Empty; }
        return prompt.Length > 0 && answer.Length > 0 ? $"User: {Clip(prompt, 400)} | Reply: {Clip(answer, 400)}" : Clip(prompt.Length > 0 ? prompt : answer, 600);
    }

    private async Task RunFallbackConsolidationAsync(TurnSettled settled)
    {
        if (!string.IsNullOrWhiteSpace(settled.SingleTool) && !string.IsNullOrWhiteSpace(settled.UserText))
        {
            try { await Brain.Get<IVennSystemOne>(ToolPrecedentsKey).LearnFromText(ToolPrecedentDomain, settled.UserText, settled.SingleTool.Trim()); }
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
                var summary = await mind.GetReadSummary(Id.Brain).ConfigureAwait(true);
                if (summary.PendingDeltaEdgeCount >= 24) { _ = await mind.RunSleepConsolidationAsync(Id.Brain).ConfigureAwait(true); }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _logger.LogDebug(error, "Background Resonance Sleep consolidation skipped for turn {RunId}.", settled.RunId);
            }
        }
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max];
}
