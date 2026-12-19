using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Identity;

public sealed record IdentitySubject(IIdentity Identity, IGrants Grants, CallerScope Callers, Func<string, CancellationToken, Task<Member>>? SignIn = null)
{
    public ISessions? Sessions { get; init; }

    public IIdentityProvider? Description { get; init; }

    public string? PrivilegedModule { get; init; }
}

public abstract partial class IdentityConformance<TIdentity> : ConformanceHarness<IdentitySubject>
{
    private const string SemanticType = "kit.note";

    protected abstract Task<IdentitySubject> Connect(CancellationToken ct);

    protected sealed override Task<IdentitySubject> ConnectSubject(CancellationToken ct) => Connect(ct);

    [Fact(Timeout = Timeout)]
    public async Task EnsureAccountIsIdempotent()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var id = Unique("account");
        var account = new Account { AccountId = id, Name = "Kit account", OwnerPrincipalId = Unique("p") };
        await s.Identity.EnsureAccount(account, ct).ConfigureAwait(false);
        await s.Identity.EnsureAccount(account with { Name = "Kit account again" }, ct).ConfigureAwait(false);
        var read = await s.Identity.ReadAccount(id, ct).ConfigureAwait(false);
        Assert.NotNull(read);
        Assert.Equal(id, read.AccountId);
        Assert.Equal(account.OwnerPrincipalId, read.OwnerPrincipalId);
        Assert.Null(await s.Identity.ReadAccount(Unique("missing"), ct).ConfigureAwait(false));
    }

    [Fact(Timeout = Timeout)]
    public async Task CreateBrainThenOwnerOfBrainIsCreator()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var (accountId, principalId) = await Account(s, ct).ConfigureAwait(false);
        var created = await s.Identity.CreateBrain(accountId, principalId, Unique("op"), "Kit circle", BrainKind.Circle, ct).ConfigureAwait(false);
        Assert.True(created.NewBrain, "a first CreateBrain reported an existing brain");
        Assert.Equal(principalId, created.Member.PrincipalId);
        Assert.Equal(MemberRole.Owner, created.Member.Role);
        var brainId = created.Member.BrainId;
        Assert.Equal(accountId, (await s.Identity.OwnerOfBrain(brainId, ct).ConfigureAwait(false))?.AccountId);
        Assert.True(await s.Identity.BrainExists(brainId, ct).ConfigureAwait(false), $"{brainId} does not exist");
        Assert.Equal(BrainKind.Circle, await s.Identity.KindOf(brainId, ct).ConfigureAwait(false));
    }

    [Fact(Timeout = Timeout)]
    public async Task CreateBrainIsIdempotentPerOperation()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var (accountId, principalId) = await Account(s, ct).ConfigureAwait(false);
        var op = Unique("op");
        var first = await s.Identity.CreateBrain(accountId, principalId, op, "Kit circle", BrainKind.Circle, ct).ConfigureAwait(false);
        var second = await s.Identity.CreateBrain(accountId, principalId, op, "Kit circle", BrainKind.Circle, ct).ConfigureAwait(false);
        Assert.Equal(first.Member.BrainId, second.Member.BrainId);
        Assert.False(second.NewBrain, $"{op}: a repeated CreateBrain reported a new brain");
    }

    [Fact(Timeout = Timeout)]
    public async Task BrainsOfListsCreatedBrain()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var (accountId, principalId) = await Account(s, ct).ConfigureAwait(false);
        var created = await s.Identity.CreateBrain(accountId, principalId, Unique("op"), "Kit circle", BrainKind.Circle, ct).ConfigureAwait(false);
        var brains = await ObserveBrain(s.Identity, principalId, created.Member.BrainId, ct).ConfigureAwait(false);
        Assert.Contains(new BrainEntry(created.Member.BrainId, BrainKind.Circle), brains);
    }

    [Fact(Timeout = Timeout)]
    public async Task KindOfUnknownIsPersonal()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var unknown = Unique("brain");
        Assert.Equal(BrainKind.Personal, await s.Identity.KindOf(unknown, ct).ConfigureAwait(false));
        Assert.False(await s.Identity.BrainExists(unknown, ct).ConfigureAwait(false), $"{unknown} exists");
    }

    [Fact(Timeout = Timeout)]
    public async Task ProvisionOwnerThenEnsureBrainIsIdempotent()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var principalId = Unique("p");
        var owner = new Member { PrincipalId = principalId, AccountId = Unique("account"), BrainId = Unique("brain"), Role = MemberRole.Owner, DisplayName = "Kit owner" };
        var first = await s.Identity.ProvisionOwner(owner, ct).ConfigureAwait(false);
        var second = await s.Identity.EnsureBrain(owner, ct).ConfigureAwait(false);
        Assert.Equal(first.Member.BrainId, second.Member.BrainId);
        Assert.False(second.NewBrain, $"{principalId}: EnsureBrain after ProvisionOwner reported a new brain");
        Assert.Equal(MemberRole.Owner, (await s.Identity.Membership(first.Member.BrainId, principalId, ct).ConfigureAwait(false))?.Role);
    }

    [Fact(Timeout = Timeout)]
    public async Task RegisterPrincipalIsIdempotent()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var principalId = Unique("p");
        Assert.False(await s.Identity.IsRegistered(principalId, ct).ConfigureAwait(false), $"{principalId} registered before registering");
        var first = await s.Identity.RegisterPrincipal(principalId, "Kit person", ct).ConfigureAwait(false);
        Assert.True(await s.Identity.IsRegistered(principalId, ct).ConfigureAwait(false), $"{principalId} not registered");
        Assert.Equal(MemberRole.Owner, first.Member.Role);
        var second = await s.Identity.RegisterPrincipal(principalId, "Kit person", ct).ConfigureAwait(false);
        Assert.Equal(first.Member.BrainId, second.Member.BrainId);
        Assert.False(second.NewBrain, $"{principalId}: a repeated registration reported a new brain");
        Assert.Equal(first.Member.BrainId, (await s.Identity.CompleteRegistration(principalId, ct).ConfigureAwait(false))?.Member.BrainId);
        Assert.Null(await s.Identity.CompleteRegistration(Unique("missing"), ct).ConfigureAwait(false));
    }

    [Fact(Timeout = Timeout)]
    public async Task SignInYieldsTheOwnerMember()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        Assert.SkipWhen(s.SignIn is null, "the subject exposes no sign-in hook");
        var principalId = Unique("p");
        var member = await s.SignIn!(principalId, ct).ConfigureAwait(false);
        Assert.Equal(principalId, member.PrincipalId);
        Assert.False(string.IsNullOrWhiteSpace(member.AccountId), $"{principalId}: the signed-in member has no account");
        Assert.False(string.IsNullOrWhiteSpace(member.BrainId), $"{principalId}: the signed-in member has no brain");
        Assert.Equal(member.BrainId, (await s.Identity.Membership(member.BrainId, principalId, ct).ConfigureAwait(false))?.BrainId);
    }

    private static Task<IReadOnlyList<BrainEntry>> ObserveBrain(IIdentity identity, string principalId, string brainId, CancellationToken ct)
        => AsyncWait.ForValueAsync(
            () => identity.BrainsOf(principalId, ct),
            brains => brains.Any(entry => entry.Id == brainId),
            timeout: TimeSpan.FromMilliseconds(Timeout),
            message: $"Brain '{brainId}' was not observed for principal '{principalId}'.",
            ct: ct);

    private static async Task<(string AccountId, string PrincipalId)> Account(IdentitySubject s, CancellationToken ct)
    {
        var owner = await Owner(s, ct).ConfigureAwait(false);
        return (owner.AccountId, owner.PrincipalId);
    }

    private static async Task<Member> Owner(IdentitySubject s, CancellationToken ct)
    {
        var provision = await s.Identity.RegisterPrincipal(Unique("p"), "Kit owner", ct).ConfigureAwait(false);
        Assert.Equal(MemberRole.Owner, provision.Member.Role);
        return provision.Member;
    }

    private static Member Guest(Member owner) => new()
    {
        PrincipalId = Unique("guest"),
        AccountId = Unique("guest-account"),
        BrainId = owner.BrainId,
        Role = MemberRole.Member,
        DisplayName = "Kit guest",
    };

    private static Caller Caller(Member member)
        => new(new Actor.Person(member.PrincipalId, member.AccountId), new BrainId(member.BrainId));

    private static Caller AppCaller(Member owner, string appId, string? conversationId = null)
        => new(new Actor.App(appId, new Actor.Person(owner.PrincipalId, owner.AccountId)), new BrainId(owner.BrainId), conversationId);
}
