using DigitalBrain.Capabilities.Secrets;

namespace DigitalBrain.Capabilities.Connections;

public static class ConnectionTransitions
{
    public static (TState Next, Signal Fact) Connect<TState>(
        this TState state, string connectorId, string connectionId, string authMethodId, SealedSecret value,
        string? account = null, DateTimeOffset? probedAt = null)
        where TState : ConnectionState
    {
        ValidateIds(state, connectorId, connectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(authMethodId);
        ArgumentNullException.ThrowIfNull(value);
        var next = state.WithSecret(authMethodId, value) with
        {
            Status = ConnectionStatus.Connected,
            Account = account ?? state.Account,
            Detail = null,
            LastProbedAt = probedAt ?? state.LastProbedAt,
        };
        return (next, new ConnectionConnected(connectorId, connectionId, authMethodId, next.Account, probedAt));
    }

    public static (TState Next, Signal Fact) ConnectOAuth<TState>(
        this TState state, string connectorId, string connectionId, OAuthGrant grant, SealedSecret access,
        SealedSecret? refresh, string? account = null, DateTimeOffset? probedAt = null)
        where TState : ConnectionState
    {
        ValidateIds(state, connectorId, connectionId);
        var next = state.WithOAuth(grant, access, refresh) with
        {
            Status = ConnectionStatus.Connected,
            Account = account ?? state.Account,
            Detail = null,
            LastProbedAt = probedAt ?? state.LastProbedAt,
        };
        return (next, new ConnectionConnected(connectorId, connectionId, grant.AuthMethodId, next.Account, probedAt));
    }

    public static (TState Next, Signal Fact) Adopt<TState>(
        this TState state, string connectorId, string connectionId, string authMethodId, string? account)
        where TState : ConnectionState
    {
        ValidateIds(state, connectorId, connectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(authMethodId);
        var next = state with
        {
            AuthMethodId = authMethodId,
            Account = account,
            Status = ConnectionStatus.Disconnected,
            Detail = "Shared into this brain; its credential is not sealed here yet.",
        };
        return (next, new ConnectionAdopted(connectorId, connectionId, authMethodId, account));
    }

    public static (TState Next, Signal Fact) Disconnect<TState>(this TState state, string connectorId, string connectionId)
        where TState : ConnectionState
    {
        ValidateIds(state, connectorId, connectionId);
        var next = state.Cleared() with { Status = ConnectionStatus.Disconnected, Detail = null };
        return (next, new ConnectionDisconnected(connectorId, connectionId));
    }

    public static (TState Next, Signal Fact) Expire<TState>(
        this TState state, string connectorId, string connectionId, string? detail = null, DateTimeOffset? probedAt = null)
        where TState : ConnectionState
    {
        ValidateIds(state, connectorId, connectionId);
        var next = state with { Status = ConnectionStatus.Expired, Detail = detail ?? state.Detail, LastProbedAt = probedAt ?? state.LastProbedAt };
        return (next, new ConnectionExpired(connectorId, connectionId, probedAt));
    }

    public static (TState Next, Signal Fact) Fail<TState>(
        this TState state, string connectorId, string connectionId, string detail, DateTimeOffset? probedAt = null)
        where TState : ConnectionState
    {
        ValidateIds(state, connectorId, connectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);
        var next = state with { Status = ConnectionStatus.Failing, Detail = detail, LastProbedAt = probedAt ?? state.LastProbedAt };
        return (next, new ConnectionFailing(connectorId, connectionId, detail, probedAt));
    }

    public static (TState Next, Signal Fact) UpdateSecrets<TState>(
        this TState state, string connectorId, string connectionId, IReadOnlyDictionary<string, SealedSecret> secrets, DateTimeOffset? expiresAt = null)
        where TState : ConnectionState
    {
        ValidateIds(state, connectorId, connectionId);
        ArgumentNullException.ThrowIfNull(secrets);
        var next = state with { Secrets = new Dictionary<string, SealedSecret>(secrets, StringComparer.Ordinal), ExpiresAt = expiresAt ?? state.ExpiresAt };
        return (next, new ConnectionUpdated(connectorId, connectionId));
    }

    public static (TState Next, Signal Fact) Share<TState>(this TState state, string connectorId, string connectionId, string recipient)
        where TState : ConnectionState
    {
        ValidateIds(state, connectorId, connectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipient);
        var next = state.WithSharing(recipient);
        return ReferenceEquals(next, state)
            ? (state, new ConnectionUpdated(connectorId, connectionId))
            : (next, new ConnectionShared(connectorId, connectionId, recipient));
    }

    public static (TState Next, Signal Fact) Unshare<TState>(this TState state, string connectorId, string connectionId, string recipient)
        where TState : ConnectionState
    {
        ValidateIds(state, connectorId, connectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipient);
        var next = state.WithoutSharing(recipient);
        return ReferenceEquals(next, state)
            ? (state, new ConnectionUpdated(connectorId, connectionId))
            : (next, new ConnectionUnshared(connectorId, connectionId, recipient));
    }

    private static void ValidateIds<TState>(TState state, string connectorId, string connectionId)
        where TState : ConnectionState
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
    }
}
