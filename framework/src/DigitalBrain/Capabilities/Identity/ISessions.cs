using DigitalBrain.Modules;
using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Identity;

[Capability("identity", 1)]
[Internal]
public interface ISessions
{
    Task<SessionIssued> Issue(SessionRequest request, CancellationToken cancellationToken = default);

    Task End(string sessionId, CancellationToken cancellationToken = default);

    Task<Member?> Validate(string sessionId, CancellationToken cancellationToken = default);
}

public sealed record SessionRequest
{
    public required Member Member { get; init; }

    public IReadOnlyDictionary<string, string> Claims { get; init; } = new Dictionary<string, string>();

    public TimeSpan? Lifetime { get; init; }
}

public sealed record SessionIssued(string SessionId, DateTimeOffset ExpiresAt);

public static class SessionClaims
{
    public const string Principal = "principal";

    public const string Account = "account";

    public const string Brain = "brain";

    public const string Role = "role";

    public static IReadOnlyList<string> IdentityOwned { get; } = [Principal, Account, Brain, Role];

    public static bool IsIdentityOwned(string? name)
        => name is not null && IdentityOwned.Any(owned => string.Equals(owned, name.Trim(), StringComparison.OrdinalIgnoreCase));

    public static void Validate(SessionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Member);
        foreach (var key in request.Claims?.Keys ?? [])
        {
            if (string.IsNullOrWhiteSpace(key)) { throw new ArgumentException("A session claim needs a name.", nameof(request)); }
            if (IsIdentityOwned(key)) { throw new ArgumentException($"The claim '{key}' is owned by identity and cannot be set on a session.", nameof(request)); }
        }

        if (request.Lifetime is { } lifetime && lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(request), lifetime, "A session lifetime is positive.");
        }
    }

    public static IReadOnlyDictionary<string, string> Of(Member member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Principal] = member.PrincipalId,
            [Account] = member.AccountId,
            [Brain] = member.BrainId,
            [Role] = member.Role.ToString(),
        };
    }
}
