using System.Collections.Immutable;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Capabilities.Identity.Model;
using IntoChat.Host.Directory;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Identity.Authority;
using IntoChat.Modules.Identity.Rules;
using IntoChat.Rules;

namespace IntoChat.Modules.Identity.Directory;

public sealed partial class OsIdentityDirectory
{
    public Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (_ephemeral is not null && _ephemeral.Contains(member.BrainId)) { return Task.FromResult<Member?>(null); }
        var caller = Stamped();
        return MutateAsync<Member?>(state =>
        {
            var brain = state.Brain(member.BrainId);
            _ = Owns(brain, caller);
            var outcome = brain.AddMember(caller, member, _time.GetUtcNow());
            var nextBrain = outcome.OrThrow(caller, member.BrainId);
            return (outcome.Changed ? state.With(nextBrain) : state, outcome.Changed, member.BrainId, nextBrain.MemberOf(member.PrincipalId));
        }, cancellationToken);
    }

    Task<Member?> IIdentityClient.EnsureMember(Member member) => EnsureMember(member, CancellationToken.None);

    public async Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken)
    {
        if (_ephemeral is not null && _ephemeral.Contains(brainScopeId)) { return; }
        var caller = Stamped();
        await MutateAsync(state =>
        {
            var brain = state.Brain(brainScopeId);
            _ = Owns(brain, caller);
            var outcome = brain.RemoveMember(caller, accountId);
            var nextBrain = outcome.OrThrow(caller, brainScopeId);
            return (outcome.Changed ? state.With(nextBrain) : state, outcome.Changed, brainScopeId, true);
        }, cancellationToken).ConfigureAwait(false);
    }

    Task IIdentityClient.RemoveMember(string brainScopeId, string accountId) => RemoveMember(brainScopeId, accountId, CancellationToken.None);

    public async Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken)
    {
        if (_ephemeral is not null && _ephemeral.Contains(brainScopeId)) { return; }
        var caller = Stamped();
        await MutateAsync(state =>
        {
            var brain = state.Brain(brainScopeId);
            _ = Owns(brain, caller);
            var outcome = brain.RemovePrincipal(caller, principalId);
            var nextBrain = outcome.OrThrow(caller, brainScopeId);
            return (outcome.Changed ? state.With(nextBrain) : state, outcome.Changed, brainScopeId, true);
        }, cancellationToken).ConfigureAwait(false);
    }

    Task IIdentityClient.RemovePrincipalMember(string brainScopeId, string principalId) => RemovePrincipalMember(brainScopeId, principalId, CancellationToken.None);

    public Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var caller = Stamped();
        if (_ephemeral is not null && _ephemeral.TryGetAuthorityRow(caller.Brain.Value, out var row))
        { return Task.FromResult(BrainAuthorityDecisions.Decide(row, caller, request)); }

        return MutateAsync<CallDecision?>(state =>
        {
            var (outcome, decision) = state.Brain(caller.Brain.Value).Authorize(caller, request);
            return (outcome.Changed ? state.With(outcome.Next) : state, outcome.Changed, caller.Brain.Value, decision);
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
            var brain = state.Brain(brainId);
            if (grant.IsCanonical)
            {
                if (!Owns(brain, caller)) { return (state, false, null, null); }
                var stored = Grant.Normalize(grant) with { Owner = string.IsNullOrEmpty(grant.Owner) ? $"brain:{brainId}" : grant.Owner, WorkspaceId = brainId, GrantedAt = now, Revoked = false };
                var remaining = brain.Grants.Where(existing => !DirectoryClaimHelper.SameCanonicalGrant(Grant.Normalize(existing), stored)).ToImmutableArray();
                return (state.With(brain with { Grants = remaining.Add(stored) }), true, brainId, stored);
            }
            _ = Owns(brain, caller);
            var outcome = brain.RecordGrant(caller, grant, now);
            if (outcome.Refused == IntoChat.Capabilities.Identity.Model.Refusal.NotOwner) { return (state, false, null, null); }
            var nextBrain = outcome.OrThrow(caller, brainId);
            var saved = nextBrain.Grants.FirstOrDefault(g => g.AppId == grant.AppId && g.SemanticTypeId == grant.SemanticTypeId && g.Mode == grant.Mode && g.WorkspaceId == brainId && !g.Revoked);
            return (outcome.Changed ? state.With(nextBrain) : state, outcome.Changed, brainId, saved);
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
        var caller = Stamped();
        var brainId = caller.Brain.Value;
        return MutateAsync<bool>(state =>
        {
            var brain = state.Brain(brainId);
            _ = Owns(brain, caller);
            var outcome = brain.RevokeGrant(caller, appId, semanticTypeId, mode);
            if (outcome.Refused == IntoChat.Capabilities.Identity.Model.Refusal.NotOwner) { return (state, false, null, false); }
            var nextBrain = outcome.OrThrow(caller, brainId);
            return (outcome.Changed ? state.With(nextBrain) : state, outcome.Changed, brainId, true);
        }, cancellationToken);
    }

    public async Task RevokeAsOwner(string brainScopeId, string grantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantId);
        var caller = Stamped();
        var revoked = await MutateAsync(state =>
        {
            var brain = state.Brain(brainScopeId);
            if (!Owns(brain, caller)) { return (state, false, null, false); }
            var remaining = brain.Grants.Where(g => !string.Equals(g.Id, grantId, StringComparison.Ordinal)).ToImmutableArray();
            return (remaining.Length != brain.Grants.Length ? state.With(brain with { Grants = remaining }) : state, remaining.Length != brain.Grants.Length, brainScopeId, true);
        }, CancellationToken.None).ConfigureAwait(false);

        if (!revoked) { throw new UnauthorizedAccessException("Only the current brain owner can manage grants."); }
    }

    public async Task<BrainProvision> RedeemExternalTicket(string issuer, string email, string? displayName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        var issuerRule = new IssuerIsKnown(issuer, _auth?.Value.TrustedIssuers ?? []);
        if (issuerRule.Broken) { throw new RuleViolationException(new Rejected("RedeemExternalTicket", [issuerRule.Name], [issuerRule.Message])); }

        var normalizedEmail = ExternalSignInTicket.NormalizeEmail(email) ?? email.Trim();
        var principalId = External.ExternalSignIn.PrincipalOf(issuer, normalizedEmail);
        var name = string.IsNullOrWhiteSpace(displayName) ? normalizedEmail : displayName.Trim();
        return await ((IIdentityClient)this).CompleteRegistration(principalId).ConfigureAwait(false)
            ?? await ((IIdentityClient)this).RegisterPrincipal(principalId, name).ConfigureAwait(false);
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
            var (book, accountId, _) = DirectoryClaimHelper.EnsureClaimAccount(state, existingPrincipal, principalId, effectiveName, now);
            var member = new Member { PrincipalId = principalId, AccountId = accountId, BrainId = brainScopeId, DisplayName = effectiveName, Role = MemberRole.Owner, JoinedAt = now };
            var next = DirectoryClaimHelper.ApplyClaimState(state.With(book), brainScopeId, accountId, member, existingPrincipal, filtered, now);
            return (next, true, brainScopeId, new BrainProvision(member, true));
        }, CancellationToken.None);
    }

    private bool Owns(BrainDirectory brain, Caller caller)
        => AuthorityShadow.Compare("identity.directory.owned-by", brain.OwnedBy(caller),
            string.Equals(caller.Brain.Value, brain.BrainId, StringComparison.Ordinal) && !caller.RemoteVerified && caller.Conversation is null && caller.IsOwnerPresent, caller, _logger);
}
