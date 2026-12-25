using Orleans.Runtime;

namespace IntoChat.AI.Agents.Tools;

[GenerateSerializer]
[Alias("IntoChat.AI.Agents.Tools.ToolApprovalPolicyState")]
public sealed class ToolApprovalPolicyState
{
    [Id(0)]
    public DateTimeOffset? SessionTrustExpiresAtUtc { get; set; }

    [Id(1)]
    public HashSet<string> AlwaysAllowedTools { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ToolApprovalPolicy : Entity<ToolApprovalPolicyState>, IToolApprovalPolicy
{
    private readonly TimeProvider _timeProvider;

    public ToolApprovalPolicy(
        [PersistentState("tool-approval-policy")] IPersistentState<ToolApprovalPolicyState> state,
        TimeProvider timeProvider)
        : base(state)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public Task<ToolApprovalStatus> GetStatusAsync(string toolName)
    {
        var now = _timeProvider.GetUtcNow();
        var hasSession = State.SessionTrustExpiresAtUtc is { } expiresAt && expiresAt > now;
        var normalized = string.IsNullOrWhiteSpace(toolName) ? string.Empty : toolName.Trim();
        var hasAlways = normalized.Length > 0 && State.AlwaysAllowedTools.Contains(normalized);
        return Task.FromResult(new ToolApprovalStatus(
            HasSessionTrust: hasSession,
            HasAlwaysAllow: hasAlways,
            SessionExpiresAtUtc: hasSession ? State.SessionTrustExpiresAtUtc : null));
    }

    public async Task GrantSessionTrustAsync(TimeSpan ttl)
    {
        if (ttl <= TimeSpan.Zero)
        {
            return;
        }

        State.SessionTrustExpiresAtUtc = _timeProvider.GetUtcNow().Add(ttl);
        await Store(State);
    }

    public async Task RevokeSessionTrustAsync()
    {
        if (State.SessionTrustExpiresAtUtc is null)
        {
            return;
        }

        State.SessionTrustExpiresAtUtc = null;
        await Store(State);
    }

    public async Task GrantAlwaysAllowAsync(string toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName))
        {
            return;
        }

        if (State.AlwaysAllowedTools.Add(toolName.Trim()))
        {
            await Store(State);
        }
    }

    public async Task RevokeAlwaysAllowAsync(string toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName))
        {
            return;
        }

        if (State.AlwaysAllowedTools.Remove(toolName.Trim()))
        {
            await Store(State);
        }
    }
}
