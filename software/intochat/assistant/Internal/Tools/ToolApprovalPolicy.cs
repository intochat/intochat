using IntoChat.Sdk.Tools.Agents;
using IntoChat.Sdk.Tools.Agents.Tools;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Assistant.Internal.Tools;

[GenerateSerializer, Alias("assistant.tool-approval-policy-state")]
internal sealed class ToolApprovalPolicyState
{
    [Id(0)] public DateTimeOffset? SessionExpiresAtUtc { get; set; }
    [Id(1)] public HashSet<string> AlwaysAllowedTools { get; set; } = new(StringComparer.Ordinal);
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
        var hasAlways = !string.IsNullOrWhiteSpace(toolName)
            && State.AlwaysAllowedTools.Contains(Normalize(toolName));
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
            State.AlwaysAllowedTools.Add(Normalize(toolName));
            await Store(State);
        }
    }

    public async Task RevokeAlwaysAllowAsync(string toolName)
    {
        if (!string.IsNullOrWhiteSpace(toolName) && State.AlwaysAllowedTools.Remove(Normalize(toolName)))
        {
            await Store(State);
        }
    }

    private static string Normalize(string toolName) => toolName.Trim().ToLowerInvariant();
}
