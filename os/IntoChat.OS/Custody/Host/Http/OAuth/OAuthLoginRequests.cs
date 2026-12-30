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
    ValueTask<bool> TryStoreAsync(string state, PendingLogin login, int capacity, DateTimeOffset now, CancellationToken ct = default);
    ValueTask<PendingLogin?> TryClaimAsync(string state, DateTimeOffset now, CancellationToken ct = default);
}

public sealed class OAuthLoginRequests(
    IOptions<OAuthConnectionsOptions> options,
    TimeProvider clock,
    IOAuthPendingLoginStore? store = null)
{
    private readonly Dictionary<string, PendingLogin> _pending = new(StringComparer.Ordinal);

    public async ValueTask<(string State, string CodeVerifier)> BeginAsync(
        string connectionKey,
        string authMethodId,
        string? target,
        string ownerPrincipal,
        string ownerBrain,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = clock.GetUtcNow();
        var state = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(48));
        var login = new PendingLogin(connectionKey, authMethodId, verifier, target, ownerPrincipal, ownerBrain, now + options.Value.LoginLifetime);

        if (store is not null)
        {
            if (!await store.TryStoreAsync(state, login, options.Value.PendingLoginCapacity, now, ct).ConfigureAwait(false))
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

    public ValueTask<PendingLogin?> TryClaimAsync(string? state, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(state)) { return ValueTask.FromResult<PendingLogin?>(null); }
        var now = clock.GetUtcNow();
        if (store is not null)
        {
            return store.TryClaimAsync(state, now, ct);
        }

        lock (_pending)
        {
            if (!_pending.TryGetValue(state, out var pending) || pending.ExpiresAt <= now) { return ValueTask.FromResult<PendingLogin?>(null); }
            _pending.Remove(state);
            return ValueTask.FromResult<PendingLogin?>(pending);
        }
    }
}
