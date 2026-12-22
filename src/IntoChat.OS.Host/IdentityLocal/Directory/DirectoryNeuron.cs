using System.Collections.Immutable;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Identity.Model;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Identity.Local.Directory;

[Neuron(IDirectory.Type)]
public sealed class DirectoryNeuron(ILogger<DirectoryNeuron> logger, TimeProvider? clock = null, IDirectoryChangeObserver? observer = null) : Neuron<DirectoryState>, IDirectory
{
    private readonly ILogger<DirectoryNeuron> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly IDirectoryChangeObserver? _observer = observer;
    private string? _lastChangedBrainId;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (DirectoryStateMigration.TryMigrate(State, out var migrated))
        {
            await Save(migrated, new DirectoryChanged("migration")).ConfigureAwait(true);
        }
        _observer?.OnDirectoryChanged(State);
    }

    protected override void OnCommitted()
    {
        var changedBrain = Interlocked.Exchange(ref _lastChangedBrainId, null);
        if (_observer is null) { return; }
        if (!string.IsNullOrEmpty(changedBrain))
        {
            _observer.OnBrainChanged(changedBrain, State.SnapshotOf(changedBrain));
            return;
        }
        _observer.OnDirectoryChanged(State);
    }

    private Task SaveBrain(string brainId, DirectoryState next, params Signal[] facts) { _lastChangedBrainId = brainId; return Save(next, facts); }
    private Task SaveBrain(string brainId, DirectoryState next, ImmutableArray<Signal> facts) { _lastChangedBrainId = brainId; return Save(next, facts); }
    public Task<Account?> ReadAccount(string accountId) => Task.FromResult(State.AccountOf(accountId));
    public Task<Account?> OwnerOfBrain(string brainId) => Task.FromResult(State.OwnerAccountOf(brainId));

    public async Task EnsureAccount(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (State.AccountOf(account.AccountId) is { } existing)
        {
            if (!string.IsNullOrEmpty(existing.OwnerPrincipalId) && !string.IsNullOrEmpty(account.OwnerPrincipalId) && !string.Equals(existing.OwnerPrincipalId, account.OwnerPrincipalId, StringComparison.Ordinal))
            { throw new InvalidOperationException("Account ownership conflict."); }
            return;
        }
        var (nextBook, _, facts) = State.ToAccountBook().EnsureAccount(account.AccountId, account.Name, account.OwnerPrincipalId, account.CreatedAt, _clock.GetUtcNow());
        if (facts.Length > 0) { await Save(State.With(nextBook), facts).ConfigureAwait(true); }
    }

    public async Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        if (State.AccountOf(accountId) is { } existing && !string.IsNullOrEmpty(existing.OwnerPrincipalId) && !string.Equals(existing.OwnerPrincipalId, principalId, StringComparison.Ordinal))
        { throw new UnauthorizedAccessException("Only the account owner can create a brain."); }
        var (nextBook, provision, facts) = State.ToAccountBook().CreateBrain(accountId, principalId, operationId, displayName, kind, _clock.GetUtcNow());
        if (!provision.NewBrain) { return provision; }
        var next = State.With(nextBook);
        next = next with { Brains = [.. next.Brains, new BrainRow { BrainId = provision.Member.BrainId, AccountId = accountId, Kind = kind }], Members = [.. next.Members, provision.Member] };
        await SaveBrain(provision.Member.BrainId, next, facts).ConfigureAwait(true);
        return provision;
    }

    public async Task<BrainProvision> EnsureBrain(Member owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (State.OwnerMemberOf(owner.BrainId) is { } existing) { return new BrainProvision(existing, false); }
        var now = _clock.GetUtcNow();
        var (nextBook, _, accountFacts) = State.ToAccountBook().EnsureAccount(owner.AccountId, owner.DisplayName, owner.PrincipalId, owner.JoinedAt, now);
        var stamped = owner with { Role = MemberRole.Owner, JoinedAt = owner.JoinedAt == default ? now : owner.JoinedAt };
        var next = State.With(nextBook);
        var brains = State.BrainOf(owner.BrainId) is null ? [.. next.Brains, new BrainRow { BrainId = owner.BrainId, AccountId = owner.AccountId, Kind = BrainKind.Personal }] : next.Brains;
        await SaveBrain(owner.BrainId, next with { Brains = brains, Members = [.. next.Members, stamped] }, ImmutableArray.Create<Signal>([.. accountFacts, new BrainCreated(owner.BrainId, owner.AccountId, BrainKind.Personal), new MemberAdded(stamped)])).ConfigureAwait(true);
        return new BrainProvision(stamped, true);
    }

    public Task<BrainProvision> ProvisionOwner(Member owner) => EnsureBrain(owner);
    public Task<bool> IsRegistered(string principalId) => Task.FromResult(State.ToAccountBook().IsRegistered(principalId));

    public async Task<BrainProvision> RegisterPrincipal(string principalId, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        var (nextBook, provision, facts) = State.ToAccountBook().RegisterPrincipal(principalId, displayName, _clock.GetUtcNow());
        if (!provision.NewBrain) { return provision; }
        var next = State.With(nextBook);
        next = next with { Brains = [.. next.Brains, new BrainRow { BrainId = provision.Member.BrainId, AccountId = provision.Member.AccountId, Kind = BrainKind.Personal }], Members = [.. next.Members, provision.Member] };
        await SaveBrain(provision.Member.BrainId, next, facts).ConfigureAwait(true);
        return provision;
    }

    public Task<BrainProvision?> CompleteRegistration(string principalId) => Task.FromResult(State.ToAccountBook().CompleteRegistration(principalId));
    public Task<BrainEntry[]> BrainsOf(string principalId) => Task.FromResult(State.BrainsOf(principalId));
    public Task<BrainKind> KindOf(string brainScopeId) => Task.FromResult(State.BrainOf(brainScopeId)?.Kind ?? BrainKind.Personal);
    public Task<bool> BrainExists(string brainScopeId) => Task.FromResult(State.BrainOf(brainScopeId) is { } b && (!string.IsNullOrEmpty(b.AccountId) || State.OwnerMemberOf(brainScopeId) is not null));
    public Task<Member?> Membership(string brainScopeId, string principalId) => Task.FromResult(State.MemberOf(brainScopeId, principalId));

    public async Task<Member?> EnsureMember(Member member)
    {
        var caller = Stamped();
        ArgumentNullException.ThrowIfNull(member);
        var brain = State.Brain(member.BrainId);
        _ = Owns(brain, caller);
        var outcome = brain.AddMember(caller, member, _clock.GetUtcNow());
        var nextBrain = outcome.OrThrow(caller, member.BrainId);
        if (outcome.Changed) { await SaveBrain(member.BrainId, State.With(nextBrain), outcome.Facts).ConfigureAwait(true); }
        return nextBrain.MemberOf(member.PrincipalId);
    }

    public async Task RemoveMember(string brainScopeId, string accountId)
    {
        var caller = Stamped();
        var brain = State.Brain(brainScopeId);
        _ = Owns(brain, caller);
        var outcome = brain.RemoveMember(caller, accountId);
        var nextBrain = outcome.OrThrow(caller, brainScopeId);
        if (outcome.Changed) { await SaveBrain(brainScopeId, State.With(nextBrain), outcome.Facts).ConfigureAwait(true); }
    }

    public async Task RemovePrincipalMember(string brainScopeId, string principalId)
    {
        var caller = Stamped();
        var brain = State.Brain(brainScopeId);
        _ = Owns(brain, caller);
        var outcome = brain.RemovePrincipal(caller, principalId);
        var nextBrain = outcome.OrThrow(caller, brainScopeId);
        if (outcome.Changed) { await SaveBrain(brainScopeId, State.With(nextBrain), outcome.Facts).ConfigureAwait(true); }
    }

    public async Task<CallDecision?> Authorize(CallRequest request)
    {
        var caller = Stamped();
        ArgumentNullException.ThrowIfNull(request);
        var (outcome, decision) = State.Brain(caller.Brain.Value).Authorize(caller, request);
        if (outcome.Changed) { await SaveBrain(caller.Brain.Value, State.With(outcome.Next), outcome.Facts).ConfigureAwait(true); }
        return decision;
    }

    public Task<Grant[]> ListGrants(string brainScopeId)
    {
        var now = _clock.GetUtcNow();
        return Task.FromResult(State.Grants.Where(g => g.WorkspaceId == brainScopeId && !g.Revoked && (g.Expires is null || g.Expires.Value > now)).ToArray());
    }

    public async Task<Grant?> GrantAsOwner(string brainId, Grant grant)
    {
        var caller = Stamped();
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(grant);
        var brain = State.Brain(brainId);
        var now = _clock.GetUtcNow();
        if (grant.IsCanonical) { return await GrantCanonicalAsOwner(brain, caller, brainId, grant, now).ConfigureAwait(true); }
        _ = Owns(brain, caller);
        var outcome = brain.RecordGrant(caller, grant, now);
        if (outcome.Refused == Refusal.NotOwner) { return null; }
        var nextBrain = outcome.OrThrow(caller, brainId);
        if (outcome.Changed) { await SaveBrain(brainId, State.With(nextBrain), outcome.Facts).ConfigureAwait(true); }
        return nextBrain.Grants.FirstOrDefault(g => g.AppId == grant.AppId && g.SemanticTypeId == grant.SemanticTypeId && g.Mode == grant.Mode && g.WorkspaceId == brainId && !g.Revoked);
    }

    public async Task<bool> RevokeAsOwner(string brainId, string appId, string semanticTypeId, GrantMode mode)
    {
        var caller = Stamped();
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        var brain = State.Brain(brainId);
        _ = Owns(brain, caller);
        var outcome = brain.RevokeGrant(caller, appId, semanticTypeId, mode);
        if (outcome.Refused == Refusal.NotOwner) { return false; }
        var nextBrain = outcome.OrThrow(caller, brainId);
        if (outcome.Changed) { await SaveBrain(brainId, State.With(nextBrain), outcome.Facts).ConfigureAwait(true); }
        return true;
    }

    public async Task<bool> RevokeGrantAsOwner(string brainId, string grantId)
    {
        var caller = Stamped();
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(grantId);
        var brain = State.Brain(brainId);
        if (!Owns(brain, caller)) { return false; }
        var remaining = brain.Grants.Where(g => !string.Equals(g.Id, grantId, StringComparison.Ordinal)).ToImmutableArray();
        if (remaining.Length != brain.Grants.Length) { await SaveBrain(brainId, State.With(brain with { Grants = remaining }), new DirectoryChanged(brainId)).ConfigureAwait(true); }
        return true;
    }

    public Task<DirectoryBrainSnapshot> SnapshotOf(string brainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        return Task.FromResult(State.SnapshotOf(brainId));
    }

    public async Task<BrainProvision> ClaimBrain(string brainScopeId, string principalId, string displayName, Grant[]? carriedGrants = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainScopeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        if (State.OwnerMemberOf(brainScopeId) is { } existingOwner)
        {
            if (!string.Equals(existingOwner.PrincipalId, principalId, StringComparison.Ordinal)) { throw new UnauthorizedAccessException("This brain is already claimed by another principal."); }
            return new BrainProvision(existingOwner, false);
        }
        var now = _clock.GetUtcNow();
        var effectiveName = string.IsNullOrWhiteSpace(displayName) ? principalId : displayName.Trim();
        var existingPrincipal = State.PrincipalOf(principalId);
        var (book, accountId, accountFacts) = DirectoryClaimHelper.EnsureClaimAccount(State, existingPrincipal, principalId, effectiveName, now);
        var member = new Member { PrincipalId = principalId, AccountId = accountId, BrainId = brainScopeId, DisplayName = effectiveName, Role = MemberRole.Owner, JoinedAt = now };
        var next = DirectoryClaimHelper.ApplyClaimState(State.With(book), brainScopeId, accountId, member, existingPrincipal, carriedGrants, now);
        await SaveBrain(brainScopeId, next, ImmutableArray.Create<Signal>([.. accountFacts, new BrainCreated(brainScopeId, accountId, BrainKind.Personal), new MemberAdded(member)])).ConfigureAwait(true);
        return new BrainProvision(member, true);
    }

    private async Task<Grant?> GrantCanonicalAsOwner(BrainDirectory brain, Caller caller, string brainId, Grant grant, DateTimeOffset now)
    {
        if (!Owns(brain, caller)) { return null; }
        var stored = Grant.Normalize(grant) with { Owner = string.IsNullOrEmpty(grant.Owner) ? $"brain:{brainId}" : grant.Owner, WorkspaceId = brainId, GrantedAt = now, Revoked = false };
        var remaining = brain.Grants.Where(existing => !DirectoryClaimHelper.SameCanonicalGrant(Grant.Normalize(existing), stored)).ToImmutableArray();
        await SaveBrain(brainId, State.With(brain with { Grants = remaining.Add(stored) }), new GrantRecorded(stored)).ConfigureAwait(true);
        return stored;
    }

    private bool Owns(BrainDirectory brain, Caller caller)
        => AuthorityShadow.Compare("identity.directory.owned-by", brain.OwnedBy(caller),
            string.Equals(caller.Brain.Value, brain.BrainId, StringComparison.Ordinal) && !caller.RemoteVerified && caller.Conversation is null && caller.IsOwnerPresent, caller, _logger);

    private Caller Stamped() => Context.Caller ?? throw new UnauthorizedAccessException("The directory acts only on a stamped caller.");
}
