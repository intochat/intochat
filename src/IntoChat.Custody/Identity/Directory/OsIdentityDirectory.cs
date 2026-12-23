using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Directory;
using IntoChat.Modules.Identity.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.Identity.Directory;

public sealed partial class OsIdentityDirectory : IIdentityDirectoryPort, IIdentityClient
{
    private readonly IIdentityDirectoryStore _store;
    private readonly TimeProvider _time;
    private readonly ICallerAmbient? _callers;
    private readonly CallerAuthority? _edge;
    private readonly EphemeralBrainRegistry? _ephemeral;
    private readonly IBrainBirths? _births;
    private readonly IOptions<AuthOptions>? _auth;
    private readonly IDirectoryChangeObserver? _observer;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _migrated;

    internal OsIdentityDirectory(
        IIdentityDirectoryStore store,
        TimeProvider? time = null,
        ICallerAmbient? callers = null,
        CallerAuthority? edge = null,
        EphemeralBrainRegistry? ephemeral = null,
        IBrainBirths? births = null,
        IOptions<AuthOptions>? auth = null,
        IDirectoryChangeObserver? observer = null,
        ILogger<OsIdentityDirectory>? logger = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _time = time ?? TimeProvider.System;
        _callers = callers;
        _edge = edge;
        _ephemeral = ephemeral;
        _births = births;
        _auth = auth;
        _observer = observer;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    private Caller Stamped()
        => _callers?.Current ?? _edge?.Current ?? throw new UnauthorizedAccessException("identity@1: the call carries no caller.");

    private async Task<DirectoryState> ReadStateAsync(CancellationToken ct)
    {
        if (!_migrated)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!_migrated)
                {
                    var current = await _store.LoadAsync(ct).ConfigureAwait(false);
                    if (DirectoryStateMigration.TryMigrate(current, out var migrated))
                    {
                        await _store.SaveAsync(migrated, ct).ConfigureAwait(false);
                        current = migrated;
                    }
                    _migrated = true;
                    _observer?.OnDirectoryChanged(current);
                    return current;
                }
            }
            finally { _gate.Release(); }
        }
        return await _store.LoadAsync(ct).ConfigureAwait(false);
    }

    private async Task<TResult> MutateAsync<TResult>(Func<DirectoryState, (DirectoryState Next, bool Changed, string? ChangedBrainId, TResult Result)> mutation, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var current = await _store.LoadAsync(ct).ConfigureAwait(false);
            if (!_migrated)
            {
                if (DirectoryStateMigration.TryMigrate(current, out var migrated))
                {
                    await _store.SaveAsync(migrated, ct).ConfigureAwait(false);
                    current = migrated;
                }
                _migrated = true;
                _observer?.OnDirectoryChanged(current);
            }

            var (next, changed, changedBrainId, result) = mutation(current);
            if (changed)
            {
                await _store.SaveAsync(next, ct).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(changedBrainId)) { _observer?.OnBrainChanged(changedBrainId, next.SnapshotOf(changedBrainId)); }
                else { _observer?.OnDirectoryChanged(next); }
            }
            return result;
        }
        finally { _gate.Release(); }
    }

    public async Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.TryGet(accountId, out var rec)
            ? rec.Account
            : (await ReadStateAsync(cancellationToken).ConfigureAwait(false)).AccountOf(accountId);

    Task<Account?> IIdentityClient.ReadAccount(string accountId) => ReadAccount(accountId, CancellationToken.None);

    public async Task<Account?> OwnerOfBrain(string brainScopeId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.TryGet(brainScopeId, out var rec)
            ? rec.Account
            : (await ReadStateAsync(cancellationToken).ConfigureAwait(false)).OwnerAccountOf(brainScopeId);

    Task<Account?> IIdentityClient.OwnerOfBrain(string brainScopeId) => OwnerOfBrain(brainScopeId, CancellationToken.None);

    public async Task EnsureAccount(Account account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        var stamped = account.CreatedAt == default ? account with { CreatedAt = _time.GetUtcNow() } : account;
        await MutateAsync<bool>(state =>
        {
            if (state.AccountOf(stamped.AccountId) is { } existing)
            {
                if (!string.IsNullOrEmpty(existing.OwnerPrincipalId) && !string.IsNullOrEmpty(stamped.OwnerPrincipalId)
                    && !string.Equals(existing.OwnerPrincipalId, stamped.OwnerPrincipalId, StringComparison.Ordinal))
                { throw new InvalidOperationException("Account ownership conflict."); }
                return (state, false, null, true);
            }
            var (nextBook, _, facts) = state.ToAccountBook().EnsureAccount(stamped.AccountId, stamped.Name, stamped.OwnerPrincipalId, stamped.CreatedAt, _time.GetUtcNow());
            return facts.Length > 0 ? (state.With(nextBook), true, null, true) : (state, false, null, true);
        }, cancellationToken).ConfigureAwait(false);
    }

    Task IIdentityClient.EnsureAccount(Account account) => EnsureAccount(account, CancellationToken.None);

    public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        return MutateAsync(state =>
        {
            if (state.AccountOf(accountId) is { } existing && !string.IsNullOrEmpty(existing.OwnerPrincipalId)
                && !string.Equals(existing.OwnerPrincipalId, principalId, StringComparison.Ordinal))
            { throw new UnauthorizedAccessException("Only the account owner can create a brain."); }
            var (nextBook, provision, _) = state.ToAccountBook().CreateBrain(accountId, principalId, operationId, displayName, kind, _time.GetUtcNow());
            if (!provision.NewBrain) { return (state, false, null, provision); }
            var next = state.With(nextBook);
            next = next with { Brains = [.. next.Brains, new BrainRow { BrainId = provision.Member.BrainId, AccountId = accountId, Kind = kind }], Members = [.. next.Members, provision.Member] };
            return (next, true, provision.Member.BrainId, provision);
        }, cancellationToken);
    }

    Task<BrainProvision> IIdentityClient.CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind)
        => CreateBrain(accountId, principalId, operationId, displayName, kind, CancellationToken.None);

    public Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return MutateAsync(state =>
        {
            if (state.OwnerMemberOf(owner.BrainId) is { } existing) { return (state, false, null, new BrainProvision(existing, false)); }
            var now = _time.GetUtcNow();
            var (nextBook, _, _) = state.ToAccountBook().EnsureAccount(owner.AccountId, owner.DisplayName, owner.PrincipalId, owner.JoinedAt, now);
            var stamped = owner with { Role = MemberRole.Owner, JoinedAt = owner.JoinedAt == default ? now : owner.JoinedAt };
            var next = state.With(nextBook);
            var brains = state.BrainOf(owner.BrainId) is null ? [.. next.Brains, new BrainRow { BrainId = owner.BrainId, AccountId = owner.AccountId, Kind = BrainKind.Personal }] : next.Brains;
            return (next with { Brains = brains, Members = [.. next.Members, stamped] }, true, owner.BrainId, new BrainProvision(stamped, true));
        }, cancellationToken);
    }

    Task<BrainProvision> IIdentityClient.EnsureBrain(Member owner) => EnsureBrain(owner, CancellationToken.None);

    public Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken) => EnsureBrain(owner, cancellationToken);
    Task<BrainProvision> IIdentityClient.ProvisionOwner(Member owner) => EnsureBrain(owner, CancellationToken.None);

    public async Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken)
        => (await ReadStateAsync(cancellationToken).ConfigureAwait(false)).ToAccountBook().IsRegistered(principalId);

    Task<bool> IIdentityClient.IsRegistered(string principalId) => IsRegistered(principalId, CancellationToken.None);

    public async Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        var provision = await RegisterPrincipalCoreAsync(principalId, displayName, cancellationToken).ConfigureAwait(false);
        if (_births is not null) { await _births.Born(provision).WaitAsync(cancellationToken).ConfigureAwait(false); }
        return provision;
    }

    Task<BrainProvision> IIdentityClient.RegisterPrincipal(string principalId, string displayName)
        => RegisterPrincipalCoreAsync(principalId, displayName, CancellationToken.None);

    private Task<BrainProvision> RegisterPrincipalCoreAsync(string principalId, string displayName, CancellationToken ct)
        => MutateAsync(state =>
        {
            var (nextBook, provision, _) = state.ToAccountBook().RegisterPrincipal(principalId, displayName, _time.GetUtcNow());
            if (!provision.NewBrain) { return (state, false, null, provision); }
            var next = state.With(nextBook);
            next = next with { Brains = [.. next.Brains, new BrainRow { BrainId = provision.Member.BrainId, AccountId = provision.Member.AccountId, Kind = BrainKind.Personal }], Members = [.. next.Members, provision.Member] };
            return (next, true, provision.Member.BrainId, provision);
        }, ct);

    public async Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken)
    {
        var provision = (await ReadStateAsync(cancellationToken).ConfigureAwait(false)).ToAccountBook().CompleteRegistration(principalId);
        if (provision is not null && _births is not null) { await _births.Born(provision).WaitAsync(cancellationToken).ConfigureAwait(false); }
        return provision;
    }

    async Task<BrainProvision?> IIdentityClient.CompleteRegistration(string principalId)
        => (await ReadStateAsync(CancellationToken.None).ConfigureAwait(false)).ToAccountBook().CompleteRegistration(principalId);

    private async Task<BrainEntry[]> BrainsOfArrayAsync(string principalId, CancellationToken ct)
        => _ephemeral is not null && _ephemeral.TryGet(principalId, out var rec)
            ? [new BrainEntry(rec.BrainId, BrainKind.Personal)]
            : (await ReadStateAsync(ct).ConfigureAwait(false)).BrainsOf(principalId);

    public async Task<IReadOnlyList<BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken)
        => await BrainsOfArrayAsync(principalId, cancellationToken).ConfigureAwait(false);

    Task<BrainEntry[]> IIdentityClient.BrainsOf(string principalId) => BrainsOfArrayAsync(principalId, CancellationToken.None);

    public async Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.Contains(brainScopeId)
            ? BrainKind.Personal
            : (await ReadStateAsync(cancellationToken).ConfigureAwait(false)).BrainOf(brainScopeId)?.Kind ?? BrainKind.Personal;

    Task<BrainKind> IIdentityClient.KindOf(string brainScopeId) => KindOf(brainScopeId, CancellationToken.None);

    public async Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken)
    {
        if (_ephemeral is not null && _ephemeral.Contains(brainScopeId)) { return true; }
        var state = await ReadStateAsync(cancellationToken).ConfigureAwait(false);
        return state.BrainOf(brainScopeId) is { } b && (!string.IsNullOrEmpty(b.AccountId) || state.OwnerMemberOf(brainScopeId) is not null);
    }

    Task<bool> IIdentityClient.BrainExists(string brainScopeId) => BrainExists(brainScopeId, CancellationToken.None);

    public async Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.TryGet(brainScopeId, out var rec)
            ? (string.Equals(rec.Owner.PrincipalId, principalId, StringComparison.Ordinal) ? rec.Owner : null)
            : (await ReadStateAsync(cancellationToken).ConfigureAwait(false)).MemberOf(brainScopeId, principalId);

    Task<Member?> IIdentityClient.Membership(string brainScopeId, string principalId) => Membership(brainScopeId, principalId, CancellationToken.None);
}
