using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace IntoChat.Host.Http.OAuth;

public sealed record PendingLogin(string ConnectionKey, string AuthMethodId, string CodeVerifier, string? Target, string OwnerPrincipal, string OwnerBrain, DateTimeOffset ExpiresAt);

/// <summary>
/// Multi-silo backing store for pending OAuth 2.1 PKCE state tokens.
/// Defaults to an in-memory store in standalone IntoChat.OS; IntoChat.Kernel registers
/// an Orleans grain-backed implementation so callbacks can land on any silo.
/// </summary>
public interface IOAuthPendingLoginStore
{
    bool TryStore(string state, PendingLogin login, int capacity, DateTimeOffset now);
    bool TryClaim(string state, DateTimeOffset now, out PendingLogin login);
}

public sealed class OAuthLoginRequests(
    IOptions<OAuthConnectionsOptions> options,
    TimeProvider clock,
    IOAuthPendingLoginStore? store = null)
{
    private readonly Dictionary<string, PendingLogin> _pending = new(StringComparer.Ordinal);

    public (string State, string CodeVerifier) Begin(string connectionKey, string authMethodId, string? target, string ownerPrincipal, string ownerBrain)
    {
        var now = clock.GetUtcNow();
        var state = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(48));
        var login = new PendingLogin(connectionKey, authMethodId, verifier, target, ownerPrincipal, ownerBrain, now + options.Value.LoginLifetime);

        if (store is not null)
        {
            if (!store.TryStore(state, login, options.Value.PendingLoginCapacity, now))
            {
                throw new InvalidOperationException("Too many pending logins. Wait for an existing request to expire.");
            }

            return (state, verifier);
        }

        lock (_pending)
        {
            foreach (var expired in _pending.Where(p => p.Value.ExpiresAt <= now).Select(p => p.Key).ToArray()) { _pending.Remove(expired); }
            if (_pending.Count >= options.Value.PendingLoginCapacity)
            {
                throw new InvalidOperationException("Too many pending logins. Wait for an existing request to expire.");
            }
            _pending.Add(state, login);
            return (state, verifier);
        }
    }

    public bool TryClaim(string? state, out PendingLogin login)
    {
        login = null!;
        if (string.IsNullOrWhiteSpace(state)) { return false; }
        var now = clock.GetUtcNow();
        if (store is not null)
        {
            return store.TryClaim(state, now, out login);
        }

        lock (_pending)
        {
            if (!_pending.TryGetValue(state, out var pending) || pending.ExpiresAt <= now) { return false; }
            _pending.Remove(state);
            login = pending;
            return true;
        }
    }
}
