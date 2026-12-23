using System.Collections.Immutable;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Capabilities.Identity.Model;
using IntoChat.Host.Configuration;
using IntoChat.Host.Directory;
using IntoChat.Modules.Identity.Authority;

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

    private BrainDirectory AsDirectory() => new()
    {
        BrainId = BrainId,
        AccountId = store.State.AccountId,
        Kind = store.State.Kind,
        Members = [.. store.State.Members],
        Grants = [.. store.State.Grants],
    };

    private DirectoryBrainSnapshot BuildSnapshot()
    {
        var now = clock.GetUtcNow();
        var owner = store.State.Members.FirstOrDefault(m => m.Role == MemberRole.Owner);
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

    private async Task PersistAsync(BrainDirectory next)
    {
        store.State.AccountId = next.AccountId;
        store.State.Kind = next.Kind;
        store.State.Members = [.. next.Members];
        store.State.Grants = [.. next.Grants];
        await store.WriteStateAsync();
        observer?.OnBrainChanged(BrainId, BuildSnapshot());
    }

    public Task<DirectoryBrainSnapshot> SnapshotAsync()
        => Task.FromResult(BuildSnapshot());

    public async Task<BrainProvision> ProvisionOwnerAsync(Member owner, BrainKind kind)
    {
        if (store.State.Members.FirstOrDefault(m => m.Role == MemberRole.Owner) is { } existing)
        {
            return new BrainProvision(existing, false);
        }

        var now = clock.GetUtcNow();
        var stamped = owner with { BrainId = BrainId, Role = MemberRole.Owner, JoinedAt = owner.JoinedAt == default ? now : owner.JoinedAt };
        store.State.AccountId = stamped.AccountId;
        store.State.Kind = kind;
        store.State.Members = [.. store.State.Members, stamped];
        await store.WriteStateAsync();
        observer?.OnBrainChanged(BrainId, BuildSnapshot());
        return new BrainProvision(stamped, true);
    }

    public Task<Member?> GetMemberAsync(string principalId)
        => Task.FromResult(store.State.Members.FirstOrDefault(m => m.PrincipalId == principalId));

    public async Task<Member?> EnsureMemberAsync(Caller caller, Member member)
    {
        var brain = AsDirectory();
        var outcome = brain.AddMember(caller, member, clock.GetUtcNow());
        var next = outcome.OrThrow(caller, BrainId);
        if (outcome.Changed) { await PersistAsync(next); }
        return next.MemberOf(member.PrincipalId);
    }

    public async Task RemoveMemberAsync(Caller caller, string accountId)
    {
        var outcome = AsDirectory().RemoveMember(caller, accountId);
        var next = outcome.OrThrow(caller, BrainId);
        if (outcome.Changed) { await PersistAsync(next); }
    }

    public async Task RemovePrincipalAsync(Caller caller, string principalId)
    {
        var outcome = AsDirectory().RemovePrincipal(caller, principalId);
        var next = outcome.OrThrow(caller, BrainId);
        if (outcome.Changed) { await PersistAsync(next); }
    }

    public async Task<CallDecision?> AuthorizeAsync(Caller caller, CallRequest request)
    {
        var (outcome, decision) = AsDirectory().Authorize(caller, request);
        if (outcome.Changed) { await PersistAsync(outcome.Next); }
        return decision;
    }

    public Task<Grant[]> ListGrantsAsync()
    {
        var now = clock.GetUtcNow();
        return Task.FromResult(store.State.Grants.Where(g => !g.Revoked && (g.Expires is null || g.Expires.Value > now)).ToArray());
    }

    public async Task<Grant?> GrantAsOwnerAsync(Caller caller, Grant grant)
    {
        var brain = AsDirectory();
        var now = clock.GetUtcNow();
        if (grant.IsCanonical)
        {
            if (!brain.OwnedBy(caller)) { return null; }
            var stored = Grant.Normalize(grant) with { Owner = string.IsNullOrEmpty(grant.Owner) ? $"brain:{BrainId}" : grant.Owner, WorkspaceId = BrainId, GrantedAt = now, Revoked = false };
            var remaining = brain.Grants.Where(existing => !DirectoryClaimHelper.SameCanonicalGrant(Grant.Normalize(existing), stored)).ToImmutableArray();
            await PersistAsync(brain with { Grants = remaining.Add(stored) });
            return stored;
        }

        var outcome = brain.RecordGrant(caller, grant, now);
        if (outcome.Refused == Refusal.NotOwner) { return null; }
        var next = outcome.OrThrow(caller, BrainId);
        if (outcome.Changed) { await PersistAsync(next); }
        return next.Grants.FirstOrDefault(g => g.AppId == grant.AppId && g.SemanticTypeId == grant.SemanticTypeId && g.Mode == grant.Mode && g.WorkspaceId == BrainId && !g.Revoked);
    }

    public async Task<bool> RevokeAsOwnerAsync(Caller caller, string appId, string semanticTypeId, GrantMode mode)
    {
        var outcome = AsDirectory().RevokeGrant(caller, appId, semanticTypeId, mode);
        if (outcome.Refused == Refusal.NotOwner) { return false; }
        var next = outcome.OrThrow(caller, BrainId);
        if (outcome.Changed) { await PersistAsync(next); }
        return true;
    }

    public async Task<bool> RevokeByIdAsOwnerAsync(Caller caller, string grantId)
    {
        var brain = AsDirectory();
        if (!brain.OwnedBy(caller)) { return false; }
        var remaining = brain.Grants.Where(g => !string.Equals(g.Id, grantId, StringComparison.Ordinal)).ToImmutableArray();
        if (remaining.Length != brain.Grants.Length) { await PersistAsync(brain with { Grants = remaining }); }
        return true;
    }
}
