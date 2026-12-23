using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Configuration;
using IntoChat.Host.Directory;

namespace IntoChat.Modules.Identity.Directory;

[Alias("identity.brain-access-grain")]
internal interface IBrainAccessGrain : IGrainWithStringKey
{
    Task<DirectoryBrainSnapshot> SnapshotAsync();
    Task<BrainProvision> ProvisionOwnerAsync(Member owner, BrainKind kind);
    Task<Member?> GetMemberAsync(string principalId);
    Task<Member?> EnsureMemberAsync(Caller caller, Member member);
    Task RemoveMemberAsync(Caller caller, string accountId);
    Task RemovePrincipalAsync(Caller caller, string principalId);
    Task<CallDecision?> AuthorizeAsync(Caller caller, CallRequest request);
    Task<Grant[]> ListGrantsAsync();
    Task<Grant?> GrantAsOwnerAsync(Caller caller, Grant grant);
    Task<bool> RevokeAsOwnerAsync(Caller caller, string appId, string semanticTypeId, GrantMode mode);
    Task<bool> RevokeByIdAsOwnerAsync(Caller caller, string grantId);
}

[GenerateSerializer, Alias("identity.brain-access-state")]
internal sealed class BrainAccessState
{
    [Id(0)] public string AccountId { get; set; } = "";
    [Id(1)] public BrainKind Kind { get; set; } = BrainKind.Personal;
    [Id(2)] public Member[] Members { get; set; } = [];
    [Id(3)] public Grant[] Grants { get; set; } = [];
}

[GrainType("identity.brain-access")]
internal sealed class BrainAccessGrain(
    [PersistentState("brain-access", IntoChatOSNames.PlatformGrainStorage)] IPersistentState<BrainAccessState> store,
    TimeProvider clock,
    IDirectoryChangeObserver? observer = null) : Grain, IBrainAccessGrain
{
    private string BrainId => this.GetPrimaryKeyString();
    private Member? Owner => store.State.Members.FirstOrDefault(m => m.Role == MemberRole.Owner);

    private DirectoryBrainSnapshot BuildSnapshot()
    {
        var now = clock.GetUtcNow();
        var owner = Owner;
        return new DirectoryBrainSnapshot
        {
            BrainId = BrainId,
            AccountId = !string.IsNullOrEmpty(store.State.AccountId) ? store.State.AccountId : owner?.AccountId,
            Members = store.State.Members,
            Grants = [.. store.State.Grants.Where(g => !g.Revoked && (g.Expires is null || g.Expires.Value > now))],
            OwnerProvisioned = owner is not null,
            Kind = store.State.Kind,
        };
    }

    private async Task PersistAsync()
    {
        await store.WriteStateAsync();
        observer?.OnBrainChanged(BrainId, BuildSnapshot());
    }

    public Task<DirectoryBrainSnapshot> SnapshotAsync()
        => Task.FromResult(BuildSnapshot());

    public async Task<BrainProvision> ProvisionOwnerAsync(Member owner, BrainKind kind)
    {
        if (Owner is { } existing) { return new BrainProvision(existing, false); }
        var now = clock.GetUtcNow();
        var stamped = owner with { BrainId = BrainId, Role = MemberRole.Owner, JoinedAt = owner.JoinedAt == default ? now : owner.JoinedAt };
        store.State.AccountId = stamped.AccountId;
        store.State.Kind = kind;
        store.State.Members = [.. store.State.Members, stamped];
        await PersistAsync();
        return new BrainProvision(stamped, true);
    }

    public Task<Member?> GetMemberAsync(string principalId)
        => Task.FromResult(store.State.Members.FirstOrDefault(m => m.PrincipalId == principalId));

    public async Task<Member?> EnsureMemberAsync(Caller caller, Member member)
    {
        ArgumentNullException.ThrowIfNull(member);
        BrainAccessRules.RequireOwner(BrainId, Owner, caller);
        if (store.State.Members.FirstOrDefault(m => m.PrincipalId == member.PrincipalId) is { } existing) { return existing; }
        if (member.Role == MemberRole.Owner) { throw new InvalidOperationException($"Brain {BrainId} already has an owner."); }
        var added = member with { JoinedAt = member.JoinedAt == default ? clock.GetUtcNow() : member.JoinedAt };
        store.State.Members = [.. store.State.Members, added];
        await PersistAsync();
        return added;
    }

    public async Task RemoveMemberAsync(Caller caller, string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        BrainAccessRules.RequireOwner(BrainId, Owner, caller);
        if (store.State.Members.Any(m => m.AccountId == accountId && m.Role == MemberRole.Owner))
        {
            throw new InvalidOperationException($"Owner of {BrainId} cannot be removed.");
        }
        var remaining = store.State.Members.Where(m => m.AccountId != accountId).ToArray();
        if (remaining.Length != store.State.Members.Length)
        {
            store.State.Members = remaining;
            await PersistAsync();
        }
    }

    public async Task RemovePrincipalAsync(Caller caller, string principalId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        BrainAccessRules.RequireOwner(BrainId, Owner, caller);
        var target = store.State.Members.FirstOrDefault(m => m.PrincipalId == principalId);
        if (target is null) { return; }
        if (target.Role == MemberRole.Owner) { throw new InvalidOperationException($"Owner of {BrainId} cannot be removed."); }
        store.State.Members = [.. store.State.Members.Where(m => m.PrincipalId != principalId)];
        await PersistAsync();
    }

    public async Task<CallDecision?> AuthorizeAsync(Caller caller, CallRequest request)
    {
        var (decision, updatedGrants) = BrainAccessRules.Authorize(store.State.Grants, caller, request);
        if (updatedGrants is not null)
        {
            store.State.Grants = updatedGrants;
            await PersistAsync();
        }
        return decision;
    }

    public Task<Grant[]> ListGrantsAsync()
    {
        var now = clock.GetUtcNow();
        return Task.FromResult(store.State.Grants.Where(g => !g.Revoked && (g.Expires is null || g.Expires.Value > now)).ToArray());
    }

    public async Task<Grant?> GrantAsOwnerAsync(Caller caller, Grant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        if (!BrainAccessRules.IsOwnedBy(BrainId, Owner, caller)) { return null; }
        var now = clock.GetUtcNow();
        if (grant.IsCanonical)
        {
            var stored = Grant.Normalize(grant) with { Owner = string.IsNullOrEmpty(grant.Owner) ? $"brain:{BrainId}" : grant.Owner, WorkspaceId = BrainId, GrantedAt = now, Revoked = false };
            store.State.Grants = [.. store.State.Grants.Where(e => !DirectoryClaimHelper.SameCanonicalGrant(Grant.Normalize(e), stored)), stored];
            await PersistAsync();
            return stored;
        }
        store.State.Grants = BrainAccessRules.RecordGrant(store.State.Grants, BrainId, grant, now);
        await PersistAsync();
        return store.State.Grants.FirstOrDefault(g => g.AppId == grant.AppId && g.SemanticTypeId == grant.SemanticTypeId && g.Mode == grant.Mode && g.WorkspaceId == BrainId && !g.Revoked);
    }

    public async Task<bool> RevokeAsOwnerAsync(Caller caller, string appId, string semanticTypeId, GrantMode mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentException.ThrowIfNullOrWhiteSpace(semanticTypeId);
        if (!BrainAccessRules.IsOwnedBy(BrainId, Owner, caller)) { return false; }
        var (grants, changed) = BrainAccessRules.RevokeGrant(store.State.Grants, BrainId, appId, semanticTypeId, mode);
        if (changed)
        {
            store.State.Grants = grants;
            await PersistAsync();
        }
        return true;
    }

    public async Task<bool> RevokeByIdAsOwnerAsync(Caller caller, string grantId)
    {
        if (!BrainAccessRules.IsOwnedBy(BrainId, Owner, caller)) { return false; }
        var remaining = store.State.Grants.Where(g => !string.Equals(g.Id, grantId, StringComparison.Ordinal)).ToArray();
        if (remaining.Length != store.State.Grants.Length)
        {
            store.State.Grants = remaining;
            await PersistAsync();
        }
        return true;
    }
}
