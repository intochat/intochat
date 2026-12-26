using IntoChat.AI.Agents.Tools;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Assistant.Internal.Tools;

[GenerateSerializer]
internal sealed class ToolApprovalPolicyState
{
    [Id(0)] public DateTimeOffset? SessionExpiresAtUtc { get; set; }
    [Id(1)] public HashSet<string> AlwaysAllowedTools { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

[GrainType("ai.tool-approval-policy")]
internal sealed class ToolApprovalPolicy(
    [PersistentState("tool-approval", "brain-state")] IPersistentState<ToolApprovalPolicyState> state,
    TimeProvider clock)
    : Neuron<ToolApprovalPolicyState>(state), IToolApprovalPolicy
{
    public Task<ToolApprovalStatus> GetStatusAsync(string toolName)
    {
        var now = clock.GetUtcNow();
        var hasSession = State.SessionExpiresAtUtc is { } exp && exp > now;
        var hasAlways = !string.IsNullOrWhiteSpace(toolName) && State.AlwaysAllowedTools.Contains(toolName.Trim());
        return Task.FromResult(new ToolApprovalStatus(hasSession, hasAlways, hasSession ? State.SessionExpiresAtUtc : null));
    }

    public async Task GrantSessionTrustAsync(TimeSpan ttl)
    {
        State.SessionExpiresAtUtc = clock.GetUtcNow().Add(ttl <= TimeSpan.Zero ? TimeSpan.FromMinutes(30) : ttl);
        await Store(State);
    }

    public async Task RevokeSessionTrustAsync()
    {
        State.SessionExpiresAtUtc = null;
        await Store(State);
    }

    public async Task GrantAlwaysAllowAsync(string toolName)
    {
        if (!string.IsNullOrWhiteSpace(toolName))
        {
            State.AlwaysAllowedTools.Add(toolName.Trim());
            await Store(State);
        }
    }

    public async Task RevokeAlwaysAllowAsync(string toolName)
    {
        if (!string.IsNullOrWhiteSpace(toolName) && State.AlwaysAllowedTools.Remove(toolName.Trim()))
        {
            await Store(State);
        }
    }
}
