using DigitalBrain.Capabilities.Identity;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Identity;

public abstract partial class IdentityConformance<TIdentity>
{
    [Fact(Timeout = Timeout)]
    public async Task EnsureMemberThenMembershipContainsIt()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        var guest = Guest(owner);
        using (s.Callers.As(Caller(owner)))
        {
            await s.Identity.EnsureMember(guest, ct).ConfigureAwait(false);
            await s.Identity.EnsureMember(guest, ct).ConfigureAwait(false);
            var read = await s.Identity.Membership(owner.BrainId, guest.PrincipalId, ct).ConfigureAwait(false);
            Assert.NotNull(read);
            Assert.Equal(MemberRole.Member, read.Role);
            Assert.Equal(guest.AccountId, read.AccountId);
            Assert.Contains(await s.Identity.BrainsOf(guest.PrincipalId, ct).ConfigureAwait(false), entry => entry.Id == owner.BrainId);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task RemovePrincipalMemberRemovesIt()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        var guest = Guest(owner);
        using (s.Callers.As(Caller(owner)))
        {
            await s.Identity.EnsureMember(guest, ct).ConfigureAwait(false);
            await s.Identity.RemovePrincipalMember(owner.BrainId, guest.PrincipalId, ct).ConfigureAwait(false);
            Assert.Null(await s.Identity.Membership(owner.BrainId, guest.PrincipalId, ct).ConfigureAwait(false));
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task OwnerCannotBeRemoved()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        using (s.Callers.As(Caller(owner)))
        {
            await Refused(() => s.Identity.RemovePrincipalMember(owner.BrainId, owner.PrincipalId, ct)).ConfigureAwait(false);
            await Refused(() => s.Identity.RemoveMember(owner.BrainId, owner.AccountId, ct)).ConfigureAwait(false);
            Assert.Equal(MemberRole.Owner, (await s.Identity.Membership(owner.BrainId, owner.PrincipalId, ct).ConfigureAwait(false))?.Role);
            Assert.Equal(owner.AccountId, (await s.Identity.OwnerOfBrain(owner.BrainId, ct).ConfigureAwait(false))?.AccountId);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task RemovePrincipalMemberUnknownIsNoOp()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        using (s.Callers.As(Caller(owner)))
        {
            await s.Identity.RemovePrincipalMember(owner.BrainId, Unique("nobody"), ct).ConfigureAwait(false);
            Assert.NotNull(await s.Identity.Membership(owner.BrainId, owner.PrincipalId, ct).ConfigureAwait(false));
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task EnsureBrainIsIdempotentUnderConcurrentCalls()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var principalId = Unique("p");
        var owner = new Member { PrincipalId = principalId, AccountId = Unique("account"), BrainId = Unique("brain"), Role = MemberRole.Owner, DisplayName = "Kit owner" };
        var account = new Account { AccountId = owner.AccountId, Name = "Kit account", OwnerPrincipalId = principalId };
        var accounts = Enumerable.Range(0, 8).Select(_ => Task.Run(() => s.Identity.EnsureAccount(account, ct), ct));
        var provisions = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(
            () => i % 2 == 0 ? s.Identity.ProvisionOwner(owner, ct) : s.Identity.EnsureBrain(owner, ct), ct))).ConfigureAwait(false);
        await Task.WhenAll(accounts).ConfigureAwait(false);
        Assert.Single(provisions, provision => provision.NewBrain);
        Assert.All(provisions, provision => Assert.Equal(owner.BrainId, provision.Member.BrainId));
        Assert.Equal(owner.AccountId, (await s.Identity.ReadAccount(owner.AccountId, ct).ConfigureAwait(false))?.AccountId);
        Assert.Equal(owner.AccountId, (await s.Identity.OwnerOfBrain(owner.BrainId, ct).ConfigureAwait(false))?.AccountId);
        Assert.Equal(MemberRole.Owner, (await s.Identity.Membership(owner.BrainId, principalId, ct).ConfigureAwait(false))?.Role);
        Assert.Single(await ObserveBrain(s.Identity, principalId, owner.BrainId, ct).ConfigureAwait(false), entry => entry.Id == owner.BrainId);
    }

    [Fact(Timeout = Timeout)]
    public async Task EnsureMemberByNonOwnerThrowsUnauthorized()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        var guest = Guest(owner);
        using (s.Callers.As(Caller(owner)))
        {
            await s.Identity.EnsureMember(guest, ct).ConfigureAwait(false);
        }

        var thirdMember = new Member
        {
            PrincipalId = Unique("p3"),
            AccountId = Unique("a3"),
            BrainId = owner.BrainId,
            Role = MemberRole.Member,
            DisplayName = "Third member",
        };

        using (s.Callers.As(Caller(guest)))
        {
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(
                () => s.Identity.EnsureMember(thirdMember, ct)).ConfigureAwait(false);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task RemoveMemberByNonOwnerThrowsUnauthorized()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var owner = await Owner(s, ct).ConfigureAwait(false);
        var guest = Guest(owner);
        using (s.Callers.As(Caller(owner)))
        {
            await s.Identity.EnsureMember(guest, ct).ConfigureAwait(false);
        }

        using (s.Callers.As(Caller(guest)))
        {
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(
                () => s.Identity.RemoveMember(owner.BrainId, owner.PrincipalId, ct)).ConfigureAwait(false);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task CreateBrainOperationIdIsScopedToAccount()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var (account1, principal1) = await Account(s, ct).ConfigureAwait(false);
        var (account2, principal2) = await Account(s, ct).ConfigureAwait(false);
        var sharedOp = Unique("scoped-op");

        var first = await s.Identity.CreateBrain(account1, principal1, sharedOp, "Brain 1", BrainKind.Circle, ct).ConfigureAwait(false);
        var second = await s.Identity.CreateBrain(account2, principal2, sharedOp, "Brain 2", BrainKind.Circle, ct).ConfigureAwait(false);

        Assert.True(first.NewBrain);
        Assert.True(second.NewBrain);
        Assert.NotEqual(first.Member.BrainId, second.Member.BrainId);
        Assert.Equal(account1, (await s.Identity.OwnerOfBrain(first.Member.BrainId, ct).ConfigureAwait(false))?.AccountId);
        Assert.Equal(account2, (await s.Identity.OwnerOfBrain(second.Member.BrainId, ct).ConfigureAwait(false))?.AccountId);
    }

    private static async Task Refused(Func<Task> remove)
    {
        try
        {
            await remove().ConfigureAwait(false);
        }
        catch (InvalidOperationException error)
        {
            Assert.NotNull(error);
        }
        catch (UnauthorizedAccessException error)
        {
            Assert.NotNull(error);
        }
    }
}
