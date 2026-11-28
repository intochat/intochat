using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Post-turn consolidation, off the reply path: a settled owner-trusted turn becomes a content-addressed episode in the agent's
/// own scope and in its squad room's shared scope, and a turn that one tool resolved becomes a System-1 precedent
/// (<see cref="ToolPrecedentsKey"/>) the pre-turn fast path reads. The baseline <c>memory</c> scope is written only by tools.
/// </summary>
[Neuron(NeuronType)]
[Reacts(typeof(IConversation), typeof(TurnSettled))]
internal sealed partial class MemoryConsolidationNeuron(ILogger<MemoryConsolidationNeuron>? logger = null) : Neuron
{
    internal const string NeuronType = "ai.memory.consolidator";
    internal const string ToolPrecedentsKey = "tools";
    internal const string ToolPrecedentDomain = "turn.tool";

    [Slot(Key = ToolPrecedentsKey, Required = false)]
    private partial IVennSystemOne? ToolPrecedents { get; }

    private ILogger Logger => (ILogger?)logger ?? OsConsoleLog.For<MemoryConsolidationNeuron>();

    [On]
    public async Task On(TurnSettled settled)
    {
        ArgumentNullException.ThrowIfNull(settled);
        var episode = Episode(settled.UserText, settled.Reply);
        if (episode.Length > 0)
        {
            if (MemoryScopes.IsAgentAssignable(settled.MemoryScopeKey))
            {
                await CaptureAsync(settled.MemoryScopeKey!, settled.AgentId, episode);
            }

            if (MemoryScopes.TryParse(settled.SquadScopeKey, out var kind, out _) && kind == MemoryScopeKind.SquadShared)
            {
                await CaptureAsync(settled.SquadScopeKey!, settled.AgentId, episode);
            }
        }

        if (!string.IsNullOrWhiteSpace(settled.SingleTool) && !string.IsNullOrWhiteSpace(settled.UserText) && ToolPrecedents is { } precedents)
        {
            try
            {
                await precedents.LearnFromText(ToolPrecedentDomain, settled.UserText, settled.SingleTool.Trim());
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Logger.LogWarning(error, "System-1 precedent for turn {RunId} could not be learned.", settled.RunId);
            }
        }
    }

    private async Task CaptureAsync(string scope, string agentId, string summary)
    {
        try
        {
            await Get<IMemory>(new NeuronId(Id.Brain, "ai.memory", scope))
                .CaptureEpisode(string.IsNullOrWhiteSpace(agentId) ? "agent" : agentId.Trim(), summary, importance: 6);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Logger.LogWarning(error, "Episode could not be consolidated into {Scope}.", scope);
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
