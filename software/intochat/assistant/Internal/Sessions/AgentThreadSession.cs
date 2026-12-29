using IntoChat.Sdk.Orleans;
using IntoChat.Software.Assistant.Contracts;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Assistant.Internal.Sessions;

[GenerateSerializer, Alias("os.ai.session-state")]
internal sealed record AgentThreadSessionState([property: Id(0)] string? SessionJson = null)
{
    public AgentThreadSessionState() : this((string?)null) { }
}

[GrainType(IAgentThreadSession.TypeName)]
internal sealed class AgentThreadSession(
    [PersistentState("agent-session", "brain-state")] IPersistentState<AgentThreadSessionState> state)
    : Neuron<AgentThreadSessionState>(state), IAgentThreadSession
{
    public Task<string?> ReadSessionJsonAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.SessionJson);
    }

    public Task SaveSessionJsonAsync(string sessionJson, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionJson);
        return Store(State with { SessionJson = sessionJson });
    }

    public Task ClearSessionAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Store(new AgentThreadSessionState(null));
    }
}
