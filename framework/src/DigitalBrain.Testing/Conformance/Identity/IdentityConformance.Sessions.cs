using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Identity;

public abstract partial class IdentityConformance<TIdentity>
{
    [Fact(Timeout = Timeout)]
    public async Task IssueThenValidateReturnsTheMember()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var sessions = RequireSessions(s);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        using (s.Callers.As(Privileged(s, owner)))
        {
            var before = DateTimeOffset.UtcNow;
            var issued = await sessions.Issue(new SessionRequest
            {
                Member = owner,
                Claims = new Dictionary<string, string> { ["sid"] = Unique("sid"), ["auth_time"] = "1761350400", ["amr"] = "pwd" },
                Lifetime = TimeSpan.FromMinutes(5),
            }, ct).ConfigureAwait(false);
            Assert.False(string.IsNullOrWhiteSpace(issued.SessionId), "the issued session has no id");
            Assert.InRange(issued.ExpiresAt, before.AddMinutes(4), DateTimeOffset.UtcNow.AddMinutes(6));
            var validated = await sessions.Validate(issued.SessionId, ct).ConfigureAwait(false);
            Assert.NotNull(validated);
            Assert.Equal(owner.PrincipalId, validated.PrincipalId);
            Assert.Equal(owner.AccountId, validated.AccountId);
            Assert.Equal(owner.BrainId, validated.BrainId);
            Assert.Equal(owner.Role, validated.Role);
            Assert.Null(await sessions.Validate(Unique("unknown-session"), ct).ConfigureAwait(false));
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task IssueRejectsIdentityOwnedClaims()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var sessions = RequireSessions(s);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        using (s.Callers.As(Privileged(s, owner)))
        {
            foreach (var claim in new[] { "principal", "account", "brain", "role", "Principal", " role " })
            {
                var request = new SessionRequest { Member = owner, Claims = new Dictionary<string, string> { [claim] = "kit-override" } };
                await Assert.ThrowsAnyAsync<ArgumentException>(() => sessions.Issue(request, ct)).ConfigureAwait(false);
            }

            await Assert.ThrowsAnyAsync<ArgumentException>(() => sessions.Issue(new SessionRequest { Member = owner, Lifetime = TimeSpan.Zero }, ct)).ConfigureAwait(false);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task EndThenValidateFails()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var sessions = RequireSessions(s);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        using (s.Callers.As(Privileged(s, owner)))
        {
            var issued = await sessions.Issue(new SessionRequest { Member = owner }, ct).ConfigureAwait(false);
            var other = await sessions.Issue(new SessionRequest { Member = owner }, ct).ConfigureAwait(false);
            await sessions.End(issued.SessionId, ct).ConfigureAwait(false);
            Assert.Null(await sessions.Validate(issued.SessionId, ct).ConfigureAwait(false));
            Assert.NotNull(await sessions.Validate(other.SessionId, ct).ConfigureAwait(false));
            await sessions.End(issued.SessionId, ct).ConfigureAwait(false);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task IssueFromUnprivilegedCallerIsDenied()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var sessions = RequireSessions(s);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        SessionIssued issued;
        using (s.Callers.As(Privileged(s, owner)))
        {
            issued = await sessions.Issue(new SessionRequest { Member = owner }, ct).ConfigureAwait(false);
        }

        foreach (var caller in new[] { AppCaller(owner, Unique("ungranted")), Caller(owner) })
        {
            using (s.Callers.As(caller))
            {
                await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => sessions.Issue(new SessionRequest { Member = owner }, ct)).ConfigureAwait(false);
                await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => sessions.Validate(issued.SessionId, ct)).ConfigureAwait(false);
                await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => sessions.End(issued.SessionId, ct)).ConfigureAwait(false);
            }
        }

        using (s.Callers.As(Privileged(s, owner)))
        {
            Assert.NotNull(await sessions.Validate(issued.SessionId, ct).ConfigureAwait(false));
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task DescribeReportsPosture()
    {
        var (s, _) = await Open().ConfigureAwait(false);
        Assert.SkipWhen(s.Description is null, "the subject exposes no identity@1 description");
        var descriptor = s.Description!.Describe();
        Assert.NotNull(descriptor);
        Assert.False(string.IsNullOrWhiteSpace(descriptor.ProviderId), "the descriptor has no id");
        Assert.True(Enum.IsDefined(descriptor.Posture), $"posture {(int)descriptor.Posture} is not Open or Secured");
        Assert.Equal(descriptor, s.Description.Describe());
    }

    [Fact(Timeout = Timeout)]
    public async Task DescribeAccountSurfaceIsNullOrResolvable()
    {
        var (s, _) = await Open().ConfigureAwait(false);
        Assert.SkipWhen(s.Description is null, "the subject exposes no identity@1 description");
        if (s.Description!.Describe().AccountSurface is not { } surface) { return; }
        Assert.NotNull(surface.Brain.Value);
        Assert.False(string.IsNullOrWhiteSpace(surface.Type), "the account surface has no neuron type");
        Assert.False(string.IsNullOrWhiteSpace(surface.Key), "the account surface has no key");
        Assert.True(NeuronId.TryParse(surface.ToString(), out var parsed) && parsed == surface, $"{surface} does not round-trip");
    }

    private static ISessions RequireSessions(IdentitySubject s)
    {
        Assert.SkipWhen(s.Sessions is null, "the subject exposes no identity@1 sessions");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(s.PrivilegedModule), "the subject names no privileged module");
        return s.Sessions!;
    }

    private static Caller Privileged(IdentitySubject s, Member owner) => AppCaller(owner, s.PrivilegedModule!);
}
