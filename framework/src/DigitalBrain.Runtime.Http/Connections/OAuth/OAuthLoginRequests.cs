using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Runtime.Http.Connections.OAuth;

public sealed record PendingLogin(string ConnectionKey, string AuthMethodId, string CodeVerifier, string? Target, string OwnerPrincipal, string OwnerBrain, DateTimeOffset ExpiresAt);

public sealed class OAuthLoginRequests(IOptions<OAuthConnectionsOptions> options, TimeProvider clock)
{
    private readonly Dictionary<string, PendingLogin> _pending = new(StringComparer.Ordinal);

    public (string State, string CodeVerifier) Begin(string connectionKey, string authMethodId, string? target, string ownerPrincipal, string ownerBrain)
    {
        lock (_pending)
        {
            var now = clock.GetUtcNow();
            foreach (var expired in _pending.Where(p => p.Value.ExpiresAt <= now).Select(p => p.Key).ToArray()) { _pending.Remove(expired); }
            if (_pending.Count >= options.Value.PendingLoginCapacity)
            {
                throw new InvalidOperationException("Too many pending logins. Wait for an existing request to expire.");
            }
            var state = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(48));
            _pending.Add(state, new(connectionKey, authMethodId, verifier, target, ownerPrincipal, ownerBrain, now + options.Value.LoginLifetime));
            return (state, verifier);
        }
    }

    public bool TryClaim(string? state, out PendingLogin login)
    {
        login = null!;
        lock (_pending)
        {
            if (state is null || !_pending.TryGetValue(state, out var pending) || pending.ExpiresAt <= clock.GetUtcNow()) { return false; }
            _pending.Remove(state);
            login = pending;
            return true;
        }
    }
}
