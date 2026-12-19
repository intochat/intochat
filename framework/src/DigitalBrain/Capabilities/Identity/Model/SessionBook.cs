namespace DigitalBrain.Capabilities.Identity.Model;

using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;

public sealed record Session(string TokenHash, string BrainId, string PrincipalId, DateTimeOffset ExpiresAt);

public sealed record SessionBook
{
    public ImmutableArray<Session> Sessions { get; init; } = [];

    public static string HashToken(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    public (SessionBook Next, Session Session, ImmutableArray<Signal> Facts) Start(
        string tokenHash,
        string brainId,
        string principalId,
        DateTimeOffset expiresAt,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);

        var active = Sessions.Where(s => s.ExpiresAt > now).ToImmutableArray();
        var session = new Session(tokenHash, brainId, principalId, expiresAt);
        var next = this with { Sessions = active.Add(session) };
        var facts = ImmutableArray.Create<Signal>(new SessionStarted(tokenHash, brainId, principalId, expiresAt));
        return (next, session, facts);
    }

    public (SessionBook Next, ImmutableArray<Signal> Facts) End(string tokenHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        var remaining = Sessions.Where(s => s.TokenHash != tokenHash).ToImmutableArray();
        return (this with { Sessions = remaining }, []);
    }

    public Session? Find(string tokenHash, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return null;
        }

        var candidate = Sessions.FirstOrDefault(s => s.TokenHash == tokenHash);
        return candidate is not null && candidate.ExpiresAt > now ? candidate : null;
    }
}
