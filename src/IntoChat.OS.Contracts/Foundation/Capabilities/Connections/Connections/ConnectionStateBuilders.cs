using DigitalBrain.Capabilities.Secrets;

namespace DigitalBrain.Capabilities.Connections;

public static class ConnectionStateBuilders
{
    public static TState WithSecret<TState>(this TState state, string authMethodId, SealedSecret value)
        where TState : ConnectionState
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(authMethodId);
        ArgumentNullException.ThrowIfNull(value);
        return state with
        {
            AuthMethodId = authMethodId,
            Secrets = new Dictionary<string, SealedSecret>(StringComparer.Ordinal) { [ConnectionState.ValueSecret] = value },
            ExpiresAt = null,
            Scopes = "",
        };
    }

    public static TState WithOAuth<TState>(this TState state, OAuthGrant grant, SealedSecret access, SealedSecret? refresh)
        where TState : ConnectionState
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(grant);
        ArgumentNullException.ThrowIfNull(access);
        var secrets = new Dictionary<string, SealedSecret>(StringComparer.Ordinal) { [ConnectionState.AccessSecret] = access };
        if (refresh is not null) { secrets[ConnectionState.RefreshSecret] = refresh; }
        return state with { AuthMethodId = grant.AuthMethodId, Secrets = secrets, ExpiresAt = grant.ExpiresAt, Scopes = grant.Scopes };
    }

    public static TState In<TState>(this TState state, ConnectionStatus status, string? detail = null)
        where TState : ConnectionState
    {
        ArgumentNullException.ThrowIfNull(state);
        return state with { Status = status, Detail = detail };
    }

    public static TState Cleared<TState>(this TState state)
        where TState : ConnectionState
    {
        ArgumentNullException.ThrowIfNull(state);
        return state with { Secrets = new Dictionary<string, SealedSecret>(StringComparer.Ordinal), ExpiresAt = null, Account = null };
    }

    public static TState WithSharing<TState>(this TState state, string recipient)
        where TState : ConnectionState
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipient);
        return state.SharedInto.Contains(recipient, StringComparer.Ordinal) ? state : state with { SharedInto = [.. state.SharedInto, recipient] };
    }

    public static TState WithoutSharing<TState>(this TState state, string recipient)
        where TState : ConnectionState
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipient);
        return !state.SharedInto.Contains(recipient, StringComparer.Ordinal) ? state : state with { SharedInto = [.. state.SharedInto.Where(s => s != recipient)] };
    }
}
