using System.Collections.Concurrent;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Identity.Local.Directory;
using IntoChat.OS.Modules.Identity.Authority;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Tests.Support.Fakes;

/// <summary>The grants of the in-memory directory behind <see cref="OsFakes.Grants"/>, keyed by the brain that owns them.</summary>
public sealed class InMemoryGrantStore
{
    private readonly ConcurrentDictionary<string, Grant> _grants = new(StringComparer.Ordinal);

    public InMemoryGrantStore(IEnumerable<Grant>? initial = null)
    {
        foreach (var grant in initial ?? [])
        {
            Add(grant);
        }
    }

    public void Add(Grant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        _grants[grant.Id] = grant;
    }

    public void Revoke(string grantId)
    {
        if (_grants.TryGetValue(grantId, out var existing))
        {
            _grants[grantId] = existing with { Revoked = true };
        }
    }

    // As the directory: a brain's grants are the ones its owner recorded ("brain:{id}").
    public Grant[] Of(string brain) => [.. _grants.Values.Where(grant => string.Equals(grant.Owner, "brain:" + brain, StringComparison.Ordinal))];
}

// The directory side of IIdentityClient for grant admission only: each person owns the brain of their own name, as JourneyOS
// people do. Decisions go through the production BrainAuthorityDecisions, so only where the authority state lives is faked.
internal sealed class InMemoryGrantDirectory(InMemoryGrantStore store) : IIdentityClient
{
    public Task<CallDecision?> Authorize(Caller? caller, CallRequest request)
        => BrainAuthorityDecisions.Authorize(
            caller,
            request,
            (_, grantsBrain) => Task.FromResult(SnapshotOf(caller?.Brain.Value ?? grantsBrain) with { Grants = store.Of(grantsBrain) }));

    public Task<Member?> Membership(string brainScopeId, string principalId)
        => Task.FromResult(string.Equals(brainScopeId, principalId, StringComparison.Ordinal) ? Owner(brainScopeId) : null);

    public Task<Grant[]> ListGrants(string brainScopeId) => Task.FromResult(store.Of(brainScopeId));

    public Task<Grant> GrantAsOwner(string brainId, Grant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        store.Add(grant);
        return Task.FromResult(grant);
    }

    public Task RevokeAsOwner(string brainId, string grantId)
    {
        store.Revoke(grantId);
        return Task.CompletedTask;
    }

    private DirectoryBrainSnapshot SnapshotOf(string brain) => new()
    {
        BrainId = brain,
        AccountId = brain,
        Members = [Owner(brain)],
        OwnerProvisioned = true,
        Kind = BrainKind.Personal,
    };

    private static Member Owner(string brain) => new()
    {
        PrincipalId = brain,
        AccountId = brain,
        BrainId = brain,
        Role = MemberRole.Owner,
        DisplayName = brain,
    };

    public Task<Account?> ReadAccount(string accountId) => throw Unsupported();
    public Task<Account?> OwnerOfBrain(string brainId) => throw Unsupported();
    public Task EnsureAccount(Account account) => throw Unsupported();
    public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind) => throw Unsupported();
    public Task<BrainProvision> EnsureBrain(Member owner) => throw Unsupported();
    public Task<BrainProvision> ProvisionOwner(Member owner) => throw Unsupported();
    public Task<bool> IsRegistered(string principalId) => throw Unsupported();
    public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName) => throw Unsupported();
    public Task<BrainProvision?> CompleteRegistration(string principalId) => throw Unsupported();
    public Task<BrainEntry[]> BrainsOf(string principalId) => throw Unsupported();
    public Task<BrainKind> KindOf(string brainScopeId) => throw Unsupported();
    public Task<bool> BrainExists(string brainScopeId) => throw Unsupported();
    public Task<Member?> EnsureMember(Member member) => throw Unsupported();
    public Task RemoveMember(string brainScopeId, string accountId) => throw Unsupported();
    public Task RemovePrincipalMember(string brainScopeId, string principalId) => throw Unsupported();
    public Task RevokeAsOwner(string brainId, string appId, string semanticTypeId, GrantMode mode) => throw Unsupported();
    public Task<BrainProvision> RedeemExternalTicket(string issuer, string email, string? displayName = null) => throw Unsupported();

    private static NotSupportedException Unsupported() => new("The grants fake keeps only the authority state that grant admission reads.");
}
