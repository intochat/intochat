using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Identity.Local.Directory;
using DigitalBrain.Rules;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Authority;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Rules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Directory;

/// <summary>
/// Unified OS host directory implementation serving both <see cref="IIdentityDirectoryPort"/> (<c>identity@1</c>)
/// and <see cref="IIdentityClient"/> over <see cref="IDirectory"/> (<see cref="DirectoryNeuron"/>) and
/// <see cref="EphemeralBrainRegistry"/>:
/// 1. Short-circuits RAM-only ephemeral guest brains without touching durable storage.
/// 2. Enters the kernel caller for platform directory operations (leaving owner-gated operations under the stamped caller).
/// 3. Notifies <see cref="IBrainBirths"/> when principals register through <see cref="IIdentityDirectoryPort"/>.
/// </summary>
public sealed class OsIdentityDirectory : IIdentityDirectoryPort, IIdentityClient
{
    private readonly Func<IDirectory> _directory;
    private readonly TimeProvider _time;
    private readonly ICallerAmbient? _callers;
    private readonly EdgeAuthority? _edge;
    private readonly EphemeralBrainRegistry? _ephemeral;
    private readonly IBrainBirths? _births;
    private readonly IOptions<AuthOptions>? _auth;

    internal OsIdentityDirectory(
        AuthorityNeurons neurons,
        TimeProvider? time = null,
        ICallerAmbient? callers = null,
        EdgeAuthority? edge = null,
        EphemeralBrainRegistry? ephemeral = null,
        IBrainBirths? births = null,
        IOptions<AuthOptions>? auth = null)
        : this(neurons.Directory, time, callers, edge, ephemeral, births, auth)
    {
        ArgumentNullException.ThrowIfNull(neurons);
    }

    internal OsIdentityDirectory(
        Func<IDirectory> directory,
        TimeProvider? time = null,
        ICallerAmbient? callers = null,
        EdgeAuthority? edge = null,
        EphemeralBrainRegistry? ephemeral = null,
        IBrainBirths? births = null,
        IOptions<AuthOptions>? auth = null)
    {
        _directory = directory ?? throw new ArgumentNullException(nameof(directory));
        _time = time ?? TimeProvider.System;
        _callers = callers;
        _edge = edge;
        _ephemeral = ephemeral;
        _births = births;
        _auth = auth;
    }

    private IDirectory Directory => _directory();

    private async Task<T> AsPlatform<T>(Func<Task<T>> call)
    {
        if (_edge is null || (_callers?.Current ?? _edge.Current)?.Actor is Actor.Kernel)
        {
            return await call().ConfigureAwait(false);
        }

        using (_edge.Enter(_edge.Kernel(BrainId.Kernel)))
        {
            return await call().ConfigureAwait(false);
        }
    }

    private async Task AsPlatform(Func<Task> call)
    {
        if (_edge is null || (_callers?.Current ?? _edge.Current)?.Actor is Actor.Kernel)
        {
            await call().ConfigureAwait(false);
            return;
        }

        using (_edge.Enter(_edge.Kernel(BrainId.Kernel)))
        {
            await call().ConfigureAwait(false);
        }
    }

    private Caller Stamped()
        => _callers?.Current ?? _edge?.Current ?? throw new UnauthorizedAccessException("identity@1: the call carries no caller.");

    public Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.TryGet(accountId, out var rec)
            ? Task.FromResult<Account?>(rec.Account)
            : AsPlatform(() => Directory.ReadAccount(accountId)).WaitAsync(cancellationToken);

    Task<Account?> IIdentityClient.ReadAccount(string accountId) => ReadAccount(accountId, CancellationToken.None);

    public Task<Account?> OwnerOfBrain(string brainScopeId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.TryGet(brainScopeId, out var rec)
            ? Task.FromResult<Account?>(rec.Account)
            : AsPlatform(() => Directory.OwnerOfBrain(brainScopeId)).WaitAsync(cancellationToken);

    Task<Account?> IIdentityClient.OwnerOfBrain(string brainScopeId) => OwnerOfBrain(brainScopeId, CancellationToken.None);

    public Task EnsureAccount(Account account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        var stamped = account.CreatedAt == default ? account with { CreatedAt = _time.GetUtcNow() } : account;
        return AsPlatform(() => Directory.EnsureAccount(stamped)).WaitAsync(cancellationToken);
    }

    Task IIdentityClient.EnsureAccount(Account account) => EnsureAccount(account, CancellationToken.None);

    public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken)
        => AsPlatform(() => Directory.CreateBrain(accountId, principalId, operationId, displayName, kind)).WaitAsync(cancellationToken);

    Task<BrainProvision> IIdentityClient.CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind)
        => CreateBrain(accountId, principalId, operationId, displayName, kind, CancellationToken.None);

    public Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return AsPlatform(() => Directory.EnsureBrain(owner)).WaitAsync(cancellationToken);
    }

    Task<BrainProvision> IIdentityClient.EnsureBrain(Member owner) => EnsureBrain(owner, CancellationToken.None);

    public Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return AsPlatform(() => Directory.ProvisionOwner(owner)).WaitAsync(cancellationToken);
    }

    Task<BrainProvision> IIdentityClient.ProvisionOwner(Member owner) => ProvisionOwner(owner, CancellationToken.None);

    public Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken)
        => AsPlatform(() => Directory.IsRegistered(principalId)).WaitAsync(cancellationToken);

    Task<bool> IIdentityClient.IsRegistered(string principalId) => IsRegistered(principalId, CancellationToken.None);

    public async Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        var provision = await AsPlatform(() => Directory.RegisterPrincipal(principalId, displayName)).WaitAsync(cancellationToken).ConfigureAwait(false);
        if (_births is not null)
        {
            await _births.Born(provision).WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return provision;
    }

    Task<BrainProvision> IIdentityClient.RegisterPrincipal(string principalId, string displayName)
        => AsPlatform(() => Directory.RegisterPrincipal(principalId, displayName));

    public async Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken)
    {
        var provision = await AsPlatform(() => Directory.CompleteRegistration(principalId)).WaitAsync(cancellationToken).ConfigureAwait(false);
        if (provision is not null && _births is not null)
        {
            await _births.Born(provision).WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return provision;
    }

    Task<BrainProvision?> IIdentityClient.CompleteRegistration(string principalId)
        => AsPlatform(() => Directory.CompleteRegistration(principalId));

    private Task<BrainEntry[]> BrainsOfArray(string principalId)
        => _ephemeral is not null && _ephemeral.TryGet(principalId, out var rec)
            ? Task.FromResult<BrainEntry[]>([new BrainEntry(rec.BrainId, BrainKind.Personal)])
            : AsPlatform(() => Directory.BrainsOf(principalId));

    public async Task<IReadOnlyList<BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken)
        => await BrainsOfArray(principalId).WaitAsync(cancellationToken).ConfigureAwait(false);

    Task<BrainEntry[]> IIdentityClient.BrainsOf(string principalId) => BrainsOfArray(principalId);

    public Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.Contains(brainScopeId)
            ? Task.FromResult(BrainKind.Personal)
            : AsPlatform(() => Directory.KindOf(brainScopeId)).WaitAsync(cancellationToken);

    Task<BrainKind> IIdentityClient.KindOf(string brainScopeId) => KindOf(brainScopeId, CancellationToken.None);

    public Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.Contains(brainScopeId)
            ? Task.FromResult(true)
            : AsPlatform(() => Directory.BrainExists(brainScopeId)).WaitAsync(cancellationToken);

    Task<bool> IIdentityClient.BrainExists(string brainScopeId) => BrainExists(brainScopeId, CancellationToken.None);

    public Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.TryGet(brainScopeId, out var rec)
            ? Task.FromResult<Member?>(string.Equals(rec.Owner.PrincipalId, principalId, StringComparison.Ordinal) ? rec.Owner : null)
            : AsPlatform(() => Directory.Membership(brainScopeId, principalId)).WaitAsync(cancellationToken);

    Task<Member?> IIdentityClient.Membership(string brainScopeId, string principalId) => Membership(brainScopeId, principalId, CancellationToken.None);

    // Caller-decided owner operations: never enter kernel; preserve the stamped caller.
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

        return BrainAuthorityDecisions.Authorize(
            caller,
            request,
            async (brain, grantsBrain) =>
            {
                var snapshot = await AsPlatform(() => Directory.SnapshotOf(brain)).ConfigureAwait(false);
                if (!string.Equals(grantsBrain, brain, StringComparison.Ordinal))
                {
                    var targetGrants = await AsPlatform(() => Directory.ListGrants(grantsBrain)).ConfigureAwait(false);
                    snapshot = snapshot with { Grants = targetGrants };
                }

                return snapshot;
            });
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

        if (_auth?.Value.Posture == IdentityPosture.Open
            && string.Equals(brainScopeId, AccountSession.DefaultLogin, StringComparison.Ordinal)
            && await OwnerOfBrain(brainScopeId, CancellationToken.None).ConfigureAwait(false) is null)
        {
            _ = await ProvisionOwner(new Member
            {
                PrincipalId = AccountSession.DefaultLogin,
                AccountId = AccountSession.DefaultLogin,
                BrainId = brainScopeId,
                DisplayName = "Owner",
                Role = MemberRole.Owner,
            }, CancellationToken.None).ConfigureAwait(false);
        }

        return await Directory.GrantAsOwner(brainScopeId, normalized).ConfigureAwait(false)
            ?? throw new UnauthorizedAccessException("Only the current brain owner can manage grants.");
    }

    public Task<bool> RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken)
        => Directory.RevokeAsOwner(Stamped().Brain.Value, appId, semanticTypeId, mode).WaitAsync(cancellationToken);

    public async Task RevokeAsOwner(string brainScopeId, string grantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantId);
        var revoked = await Directory.RevokeGrantAsOwner(brainScopeId, grantId).ConfigureAwait(false);
        if (!revoked)
        {
            throw new UnauthorizedAccessException("Only the current brain owner can manage grants.");
        }
    }

    [Obsolete("Use RevokeAsOwner with grantId")]
    public async Task RevokeAsOwner(string brainScopeId, string appId, string semanticTypeId, GrantMode mode)
    {
        var revoked = await Directory.RevokeAsOwner(brainScopeId, appId, semanticTypeId, mode).ConfigureAwait(false);
        if (!revoked)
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

public static class OsDirectoryHosting
{
    public static IServiceCollection AddOsDirectoryPort(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(sp => new OsIdentityDirectory(
            sp.GetRequiredService<AuthorityNeurons>(),
            sp.GetService<TimeProvider>(),
            sp.GetService<ICallerAmbient>(),
            sp.GetService<EdgeAuthority>(),
            sp.GetService<EphemeralBrainRegistry>(),
            sp.GetService<IBrainBirths>(),
            sp.GetService<IOptions<AuthOptions>>()));
        services.TryAddSingleton<IIdentityDirectoryPort>(sp => sp.GetRequiredService<OsIdentityDirectory>());
        services.TryAddSingleton<IIdentityClient>(sp => sp.GetRequiredService<OsIdentityDirectory>());
        return services;
    }
}
