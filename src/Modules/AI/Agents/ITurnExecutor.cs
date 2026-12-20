using DigitalBrain;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.AI.Agents;

internal interface ITurnExecutor
{
    bool CanExecute(ResolvedModel resolved);

    IAsyncEnumerable<AgentTurnEvent> ExecuteAsync(
        IServiceProvider services,
        BrainId brain,
        TurnPlan plan,
        ResolvedModel resolved,
        CancellationToken ct = default);
}

internal sealed class AntigravityTurnExecutor : ITurnExecutor
{
    public static AntigravityTurnExecutor Instance { get; } = new();

    public bool CanExecute(ResolvedModel resolved)
        => ProviderTable.Get(resolved.Provider)?.Section == ModelSection.Agent
            && resolved.Provider == AiProvider.Antigravity;

    public IAsyncEnumerable<AgentTurnEvent> ExecuteAsync(
        IServiceProvider services,
        BrainId brain,
        TurnPlan plan,
        ResolvedModel resolved,
        CancellationToken ct = default)
        => ExternalAgentTurnDispatcher.RunAntigravityAsync(services, brain, plan, resolved, ct);
}
