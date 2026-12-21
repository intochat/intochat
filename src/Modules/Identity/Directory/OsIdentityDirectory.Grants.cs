using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Authority;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Rules;

namespace IntoChat.OS.Modules.Identity.Directory;

public sealed partial class OsIdentityDirectory
{
    public Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(member);
        return _ephemeral is not null && _ephemeral.Contains(member.BrainId)
            ? Task.FromResult<Member?>(null)
            : Directory.EnsureMember(member).WaitAsync(cancellationToken);
    }

    Task<Member?> IIdentityClient.EnsureMember(Member member) => EnsureMember(member, CancellationToken.None);

    public Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.Contains(brainScopeId)
            ? Task.CompletedTask
            : Directory.RemoveMember(brainScopeId, accountId).WaitAsync(cancellationToken);

    Task IIdentityClient.RemoveMember(string brainScopeId, string accountId) => RemoveMember(brainScopeId, accountId, CancellationToken.None);

    public Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.Contains(brainScopeId)
            ? Task.CompletedTask
            : Directory.RemovePrincipalMember(brainScopeId, principalId).WaitAsync(cancellationToken);

    Task IIdentityClient.RemovePrincipalMember(string brainScopeId, string principalId) => RemovePrincipalMember(brainScopeId, principalId, CancellationToken.None);

    public Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var caller = _callers?.Current;
        if (caller is not null && _ephemeral is not null && _ephemeral.TryGetAuthorityRow(caller.Brain.Value, out var row))
        {
            return Task.FromResult(BrainAuthorityDecisions.Decide(row, caller, request)).WaitAsync(cancellationToken);
        }

        return Directory.Authorize(request).WaitAsync(cancellationToken);
    }

    public Task<CallDecision?> Authorize(Caller? caller, CallRequest request)
    {
        if (caller is not null && _ephemeral is not null && _ephemeral.TryGetAuthorityRow(caller.Brain.Value, out var row))
        {
            return Task.FromResult(BrainAuthorityDecisions.Decide(row, caller, request));
        }

        return BrainAuthorityDecisions.Authorize(caller, request, ReadAuthorizationSnapshotAsync);
    }

    private async Task<DigitalBrain.Identity.Local.Directory.DirectoryBrainSnapshot> ReadAuthorizationSnapshotAsync(string brain, string grantsBrain)
    {
        var snapshot = await AsPlatform(() => Directory.SnapshotOf(brain)).ConfigureAwait(false);
        if (!string.Equals(grantsBrain, brain, StringComparison.Ordinal))
        {
            var targetGrants = await AsPlatform(() => Directory.ListGrants(grantsBrain)).ConfigureAwait(false);
            snapshot = snapshot with { Grants = targetGrants };
        }

        return snapshot;
    }

    private Task<Grant[]> ListGrantsArray(string brainScopeId)
        => _ephemeral is not null && _ephemeral.TryGet(brainScopeId, out var rec)
            ? Task.FromResult(rec.ToAuthorityRow().Grants)
            : AsPlatform(() => Directory.ListGrants(brainScopeId));

    public async Task<IReadOnlyList<Grant>> ListGrants(string brainScopeId, CancellationToken cancellationToken)
        => await ListGrantsArray(brainScopeId).WaitAsync(cancellationToken).ConfigureAwait(false);

    Task<Grant[]> IIdentityClient.ListGrants(string brainScopeId) => ListGrantsArray(brainScopeId);

    public Task<Grant?> GrantAsOwner(Grant grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var brainId = string.IsNullOrWhiteSpace(grant.WorkspaceId) ? Stamped().Brain.Value : grant.WorkspaceId;
        return Directory.GrantAsOwner(brainId, grant).WaitAsync(cancellationToken);
    }

    public async Task<Grant> GrantAsOwner(string brainScopeId, Grant grant)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainScopeId);
        ArgumentNullException.ThrowIfNull(grant);
        var normalized = Grant.Normalize(grant);
        if (normalized.Target.Length > 0 && !BrainAuthorityDecisions.InBrain(normalized.Target, brainScopeId))
        {
            throw new UnauthorizedAccessException("A brain owner grants access only to neurons in that brain.");
        }

        var caller = _callers?.Current ?? _edge?.Current;
        await EnsureOpenOwnerProvisionedIfNeededAsync(brainScopeId).ConfigureAwait(false);
        using (_edge is not null && caller is not null && (_callers?.Current ?? _edge.Current) is null ? _edge.Enter(caller) : null)
        {
            return await Directory.GrantAsOwner(brainScopeId, normalized).ConfigureAwait(false)
                ?? throw new UnauthorizedAccessException("Only the current brain owner can manage grants.");
        }
    }

    private async Task EnsureOpenOwnerProvisionedIfNeededAsync(string brainScopeId)
    {
        if ((_auth?.Value.Posture ?? IdentityPosture.Open) != IdentityPosture.Open
            || !string.Equals(brainScopeId, AccountSession.DefaultLogin, StringComparison.Ordinal)
            || await OwnerOfBrain(brainScopeId, CancellationToken.None).ConfigureAwait(false) is not null)
        {
            return;
        }

        _ = await ProvisionOwner(new Member
        {
            PrincipalId = AccountSession.DefaultLogin,
            AccountId = AccountSession.DefaultLogin,
            BrainId = brainScopeId,
            DisplayName = "Owner",
            Role = MemberRole.Owner,
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public Task<bool> RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken)
        => Directory.RevokeAsOwner(Stamped().Brain.Value, appId, semanticTypeId, mode).WaitAsync(cancellationToken);

    public async Task RevokeAsOwner(string brainScopeId, string grantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantId);
        if (!await Directory.RevokeGrantAsOwner(brainScopeId, grantId).ConfigureAwait(false))
        {
            throw new UnauthorizedAccessException("Only the current brain owner can manage grants.");
        }
    }

    public async Task<BrainProvision> RedeemExternalTicket(string issuer, string email, string? displayName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        var issuerRule = new IssuerIsKnown(issuer, _auth?.Value.TrustedIssuers ?? []);
        if (issuerRule.Broken)
        {
            throw new RuleViolationException(new Rejected("RedeemExternalTicket", [issuerRule.Name], [issuerRule.Message]));
        }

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
        {
            throw new ArgumentException("An ephemeral try identity cannot claim a brain.", nameof(principalId));
        }

        Grant[]? filtered = carriedGrants is { Length: > 0 }
            ? [.. carriedGrants.Where(g => !string.Equals(Grant.Normalize(g).Grantee, "app:" + GuestSurface.AppId, StringComparison.Ordinal))]
            : null;
        return AsPlatform(() => Directory.ClaimBrain(brainScopeId, principalId, displayName, filtered));
    }
}
