using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Directory;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Identity.Authority;

namespace IntoChat.Modules.Identity.Directory;

public sealed partial class OsIdentityDirectory
{
    public Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (_ephemeral is not null && _ephemeral.Contains(member.BrainId)) { return Task.FromResult<Member?>(null); }
        var caller = Stamped();
        if (_grains is not null) { return _grains.GetGrain<IBrainAccessGrain>(member.BrainId).EnsureMemberAsync(caller, member).WaitAsync(cancellationToken); }
        return MutateAsync<Member?>(state =>
        {
            BrainAccessRules.RequireOwner(member.BrainId, state.OwnerMemberOf(member.BrainId), caller);
            if (state.MemberOf(member.BrainId, member.PrincipalId) is { } existing) { return (state, false, member.BrainId, existing); }
            if (member.Role == MemberRole.Owner) { throw new InvalidOperationException($"Brain {member.BrainId} already has an owner."); }
            var added = member with { JoinedAt = member.JoinedAt == default ? _time.GetUtcNow() : member.JoinedAt };
            return (state with { Members = [.. state.Members, added] }, true, member.BrainId, added);
        }, cancellationToken);
    }

    Task<Member?> IIdentityClient.EnsureMember(Member member) => EnsureMember(member, CancellationToken.None);

    public async Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        if (_ephemeral is not null && _ephemeral.Contains(brainScopeId)) { return; }
        var caller = Stamped();
        await MutateAsync(state =>
        {
            BrainAccessRules.RequireOwner(brainScopeId, state.OwnerMemberOf(brainScopeId), caller);
            if (state.Members.Any(m => m.BrainId == brainScopeId && m.AccountId == accountId && m.Role == MemberRole.Owner))
            {
                throw new InvalidOperationException($"Owner of {brainScopeId} cannot be removed.");
            }
            var remaining = state.Members.Where(m => !(m.BrainId == brainScopeId && m.AccountId == accountId)).ToArray();
            var changed = remaining.Length != state.Members.Length;
            return (changed ? state with { Members = remaining } : state, changed, brainScopeId, true);
        }, cancellationToken).ConfigureAwait(false);
    }

    Task IIdentityClient.RemoveMember(string brainScopeId, string accountId) => RemoveMember(brainScopeId, accountId, CancellationToken.None);

    public async Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        if (_ephemeral is not null && _ephemeral.Contains(brainScopeId)) { return; }
        var caller = Stamped();
        await MutateAsync(state =>
        {
            BrainAccessRules.RequireOwner(brainScopeId, state.OwnerMemberOf(brainScopeId), caller);
            var target = state.MemberOf(brainScopeId, principalId);
            if (target is null) { return (state, false, brainScopeId, true); }
            if (target.Role == MemberRole.Owner) { throw new InvalidOperationException($"Owner of {brainScopeId} cannot be removed."); }
            var remaining = state.Members.Where(m => !(m.BrainId == brainScopeId && m.PrincipalId == principalId)).ToArray();
            return (state with { Members = remaining }, true, brainScopeId, true);
        }, cancellationToken).ConfigureAwait(false);
    }

    Task IIdentityClient.RemovePrincipalMember(string brainScopeId, string principalId) => RemovePrincipalMember(brainScopeId, principalId, CancellationToken.None);

    public Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var caller = Stamped();
        if (_ephemeral is not null && _ephemeral.TryGetAuthorityRow(caller.Brain.Value, out var row))
        { return Task.FromResult(BrainAuthorityDecisions.Decide(row, caller, request)); }

        if (_grains is not null) { return _grains.GetGrain<IBrainAccessGrain>(caller.Brain.Value).AuthorizeAsync(caller, request).WaitAsync(cancellationToken); }

        return MutateAsync<CallDecision?>(state =>
        {
            var brainId = caller.Brain.Value;
            var brainGrants = state.Grants.Where(g => g.WorkspaceId == brainId).ToArray();
            var (decision, updated) = BrainAccessRules.Authorize(brainGrants, caller, request);
            return (updated is not null ? state.WithBrainGrants(brainId, updated) : state, updated is not null, brainId, decision);
        }, cancellationToken);
    }

    public Task<CallDecision?> Authorize(Caller? caller, CallRequest request)
    {
        if (caller is not null && _ephemeral is not null && _ephemeral.TryGetAuthorityRow(caller.Brain.Value, out var row))
        { return Task.FromResult(BrainAuthorityDecisions.Decide(row, caller, request)); }

        return BrainAuthorityDecisions.Authorize(caller, request, ReadAuthorizationSnapshotAsync);
    }

    private async Task<DirectoryBrainSnapshot> ReadAuthorizationSnapshotAsync(string brain, string grantsBrain)
    {
        var state = await ReadStateAsync(CancellationToken.None).ConfigureAwait(false);
        var snapshot = state.SnapshotOf(brain);
        if (!string.Equals(grantsBrain, brain, StringComparison.Ordinal))
        {
            var now = _time.GetUtcNow();
            var targetGrants = state.Grants.Where(g => g.WorkspaceId == grantsBrain && !g.Revoked && (g.Expires is null || g.Expires.Value > now)).ToArray();
            snapshot = snapshot with { Grants = targetGrants };
        }
        return snapshot;
    }

    private async Task<Grant[]> ListGrantsArrayAsync(string brainScopeId, CancellationToken ct)
    {
        if (_ephemeral is not null && _ephemeral.TryGet(brainScopeId, out var rec)) { return rec.ToAuthorityRow().Grants; }
        var state = await ReadStateAsync(ct).ConfigureAwait(false);
        var now = _time.GetUtcNow();
        return [.. state.Grants.Where(g => g.WorkspaceId == brainScopeId && !g.Revoked && (g.Expires is null || g.Expires.Value > now))];
    }

    public async Task<IReadOnlyList<Grant>> ListGrants(string brainScopeId, CancellationToken cancellationToken)
        => await ListGrantsArrayAsync(brainScopeId, cancellationToken).ConfigureAwait(false);

    Task<Grant[]> IIdentityClient.ListGrants(string brainScopeId) => ListGrantsArrayAsync(brainScopeId, CancellationToken.None);

    public Task<Grant?> GrantAsOwner(Grant grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var brainId = string.IsNullOrWhiteSpace(grant.WorkspaceId) ? Stamped().Brain.Value : grant.WorkspaceId;
        return GrantAsOwnerCoreAsync(brainId, grant, cancellationToken);
    }

    public async Task<Grant> GrantAsOwner(string brainScopeId, Grant grant)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainScopeId);
        ArgumentNullException.ThrowIfNull(grant);
        var normalized = Grant.Normalize(grant);
        if (normalized.Target.Length > 0 && !BrainAuthorityDecisions.InBrain(normalized.Target, brainScopeId))
        { throw new UnauthorizedAccessException("A brain owner grants access only to neurons in that brain."); }

        await EnsureOpenOwnerProvisionedIfNeededAsync(brainScopeId).ConfigureAwait(false);
        return await GrantAsOwnerCoreAsync(brainScopeId, normalized, CancellationToken.None).ConfigureAwait(false)
            ?? throw new UnauthorizedAccessException("Only the current brain owner can manage grants.");
    }

    private Task<Grant?> GrantAsOwnerCoreAsync(string brainId, Grant grant, CancellationToken ct)
    {
        var caller = Stamped();
        var now = _time.GetUtcNow();
        return MutateAsync<Grant?>(state =>
        {
            if (!BrainAccessRules.IsOwnedBy(brainId, state.OwnerMemberOf(brainId), caller)) { return (state, false, null, null); }
            var brainGrants = state.Grants.Where(g => g.WorkspaceId == brainId).ToArray();
            if (grant.IsCanonical)
            {
                var stored = Grant.Normalize(grant) with { Owner = string.IsNullOrEmpty(grant.Owner) ? $"brain:{brainId}" : grant.Owner, WorkspaceId = brainId, GrantedAt = now, Revoked = false };
                var updated = brainGrants.Where(e => !DirectoryClaimHelper.SameCanonicalGrant(Grant.Normalize(e), stored)).Append(stored).ToArray();
                return (state.WithBrainGrants(brainId, updated), true, brainId, stored);
            }
            var recorded = BrainAccessRules.RecordGrant(brainGrants, brainId, grant, now);
            var saved = recorded.FirstOrDefault(g => g.AppId == grant.AppId && g.SemanticTypeId == grant.SemanticTypeId && g.Mode == grant.Mode && g.WorkspaceId == brainId && !g.Revoked);
            return (state.WithBrainGrants(brainId, recorded), true, brainId, saved);
        }, ct);
    }

    private async Task EnsureOpenOwnerProvisionedIfNeededAsync(string brainScopeId)
    {
        if ((_auth?.Value.Posture ?? IdentityPosture.Open) != IdentityPosture.Open
            || !string.Equals(brainScopeId, AccountSession.DefaultLogin, StringComparison.Ordinal)
            || await OwnerOfBrain(brainScopeId, CancellationToken.None).ConfigureAwait(false) is not null)
        { return; }

        _ = await ProvisionOwner(new Member { PrincipalId = AccountSession.DefaultLogin, AccountId = AccountSession.DefaultLogin, BrainId = brainScopeId, DisplayName = "Owner", Role = MemberRole.Owner }, CancellationToken.None).ConfigureAwait(false);
    }

    public Task<bool> RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentException.ThrowIfNullOrWhiteSpace(semanticTypeId);
        var caller = Stamped();
        var brainId = caller.Brain.Value;
        return MutateAsync<bool>(state =>
        {
            if (!BrainAccessRules.IsOwnedBy(brainId, state.OwnerMemberOf(brainId), caller)) { return (state, false, null, false); }
            var brainGrants = state.Grants.Where(g => g.WorkspaceId == brainId).ToArray();
            var (updated, changed) = BrainAccessRules.RevokeGrant(brainGrants, brainId, appId, semanticTypeId, mode);
            return (changed ? state.WithBrainGrants(brainId, updated) : state, changed, brainId, true);
        }, cancellationToken);
    }

    public async Task RevokeAsOwner(string brainScopeId, string grantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantId);
        var caller = Stamped();
        var revoked = await MutateAsync(state =>
        {
            if (!BrainAccessRules.IsOwnedBy(brainScopeId, state.OwnerMemberOf(brainScopeId), caller)) { return (state, false, null, false); }
            var brainGrants = state.Grants.Where(g => g.WorkspaceId == brainScopeId).ToArray();
            var remaining = brainGrants.Where(g => !string.Equals(g.Id, grantId, StringComparison.Ordinal)).ToArray();
            var changed = remaining.Length != brainGrants.Length;
            return (changed ? state.WithBrainGrants(brainScopeId, remaining) : state, changed, brainScopeId, true);
        }, CancellationToken.None).ConfigureAwait(false);

        if (!revoked) { throw new UnauthorizedAccessException("Only the current brain owner can manage grants."); }
    }

    public Task<BrainProvision> ClaimEphemeralBrain(string brainScopeId, string principalId, string displayName, Grant[]? carriedGrants = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainScopeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        if (principalId.StartsWith(GuestSurface.BrainPrefix, StringComparison.OrdinalIgnoreCase))
        { throw new ArgumentException("An ephemeral try identity cannot claim a brain.", nameof(principalId)); }

        Grant[]? filtered = carriedGrants is { Length: > 0 }
            ? [.. carriedGrants.Where(g => !string.Equals(Grant.Normalize(g).Grantee, "app:" + GuestSurface.AppId, StringComparison.Ordinal))]
            : null;
        return MutateAsync<BrainProvision>(state =>
        {
            if (state.OwnerMemberOf(brainScopeId) is { } existingOwner)
            {
                if (!string.Equals(existingOwner.PrincipalId, principalId, StringComparison.Ordinal)) { throw new UnauthorizedAccessException("This brain is already claimed by another principal."); }
                return (state, false, null, new BrainProvision(existingOwner, false));
            }
            var now = _time.GetUtcNow();
            var effectiveName = string.IsNullOrWhiteSpace(displayName) ? principalId : displayName.Trim();
            var existingPrincipal = state.PrincipalOf(principalId);
            var (withAccount, accountId) = DirectoryClaimHelper.EnsureClaimAccount(state, existingPrincipal, principalId, effectiveName, now);
            var member = new Member { PrincipalId = principalId, AccountId = accountId, BrainId = brainScopeId, DisplayName = effectiveName, Role = MemberRole.Owner, JoinedAt = now };
            var next = DirectoryClaimHelper.ApplyClaimState(withAccount, brainScopeId, accountId, member, existingPrincipal, filtered, now);
            return (next, true, brainScopeId, new BrainProvision(member, true));
        }, CancellationToken.None);
    }
}
