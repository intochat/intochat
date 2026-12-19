using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Identity.Model;

namespace DigitalBrain.Testing.Conformance.Identity;

public sealed partial class InMemoryIdentityDirectory(TimeProvider? time = null, ICallerAmbient? callers = null)
    : IIdentityDirectoryPort, IIdentitySessionPort
{
    private static readonly TimeSpan DefaultSessionLifetime = TimeSpan.FromHours(8);

    private readonly Lock _gate = new();
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, BrainDirectory> _brains = new(StringComparer.Ordinal);
    private readonly List<ISignInHandler> _handlers = [];
    private readonly ICallerAmbient _callers = callers ?? TestCallerAmbient.Instance;
    private AccountBook _accounts = new();
    private SessionBook _sessions = new();

    public IdentityProviderDescriptor Descriptor { get; set; } = new() { ProviderId = "memory", Posture = IdentityPosture.Secured };

    public async Task<Member> SignIn(string principalId, CancellationToken cancellationToken)
    {
        var provision = await RegisterPrincipal(principalId, principalId, cancellationToken).ConfigureAwait(false);
        ISignInHandler[] handlers;
        lock (_gate) { handlers = [.. _handlers]; }
        foreach (var handler in handlers)
        {
            try { await handler.SignedIn(provision.Member, cancellationToken).ConfigureAwait(false); }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested && error is not OutOfMemoryException) { _ = error; }
        }
        return provision.Member;
    }

    public void AddSignInHandler(ISignInHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate) { _handlers.Add(handler); }
    }

    public Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken)
    {
        lock (_gate) { return Task.FromResult(_accounts.AccountOf(accountId)); }
    }

    public Task<Account?> OwnerOfBrain(string brainId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var brain = BrainLocked(brainId);
            var accountId = string.IsNullOrEmpty(brain.AccountId) ? brain.Owner?.AccountId ?? "" : brain.AccountId;
            return Task.FromResult(string.IsNullOrEmpty(accountId) ? null : _accounts.AccountOf(accountId));
        }
    }

    public Task EnsureAccount(Account account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        lock (_gate)
        {
            var (next, _, _) = _accounts.EnsureAccount(account.AccountId, account.Name, account.OwnerPrincipalId, account.CreatedAt, _time.GetUtcNow());
            _accounts = next;
        }
        return Task.CompletedTask;
    }

    public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);

        lock (_gate)
        {
            var (next, provision, _) = _accounts.CreateBrain(accountId, principalId, operationId, displayName, kind, _time.GetUtcNow());
            _accounts = next;
            if (provision.NewBrain)
            {
                _brains[provision.Member.BrainId] = new BrainDirectory
                {
                    BrainId = provision.Member.BrainId,
                    AccountId = accountId,
                    Kind = kind,
                    Members = [provision.Member],
                };
            }
            return Task.FromResult(provision);
        }
    }

    public Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        lock (_gate)
        {
            var brain = BrainLocked(owner.BrainId);
            if (brain.Owner is { } existing) { return Task.FromResult(new BrainProvision(existing, false)); }

            var now = _time.GetUtcNow();
            var (nextAccounts, _, _) = _accounts.EnsureAccount(owner.AccountId, owner.DisplayName, owner.PrincipalId, owner.JoinedAt, now);
            _accounts = nextAccounts;

            var stamped = owner with { Role = MemberRole.Owner, JoinedAt = owner.JoinedAt == default ? now : owner.JoinedAt };
            _brains[owner.BrainId] = brain with { AccountId = owner.AccountId, Kind = brain.Kind, Members = brain.Members.Add(stamped) };
            return Task.FromResult(new BrainProvision(stamped, true));
        }
    }

    public Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken)
        => EnsureBrain(owner, cancellationToken);

    public Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken)
    {
        lock (_gate) { return Task.FromResult(_accounts.IsRegistered(principalId)); }
    }

    public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        lock (_gate)
        {
            var (next, provision, _) = _accounts.RegisterPrincipal(principalId, displayName, _time.GetUtcNow());
            _accounts = next;
            if (provision.NewBrain)
            {
                _brains[provision.Member.BrainId] = new BrainDirectory
                {
                    BrainId = provision.Member.BrainId,
                    AccountId = provision.Member.AccountId,
                    Kind = BrainKind.Personal,
                    Members = [provision.Member],
                };
            }
            return Task.FromResult(provision);
        }
    }

    public Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken)
    {
        lock (_gate) { return Task.FromResult(_accounts.CompleteRegistration(principalId)); }
    }

    public Task<IReadOnlyList<BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var list = _brains.Values
                .Where(b => b.Members.Any(m => m.PrincipalId == principalId))
                .Select(b => new BrainEntry(b.BrainId, b.Kind))
                .OrderBy(entry => entry.Id, StringComparer.Ordinal)
                .ToArray();
            return Task.FromResult<IReadOnlyList<BrainEntry>>(list);
        }
    }

    public Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken)
    {
        lock (_gate) { return Task.FromResult(_brains.TryGetValue(brainScopeId, out var brain) ? brain.Kind : BrainKind.Personal); }
    }

    public Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken)
    {
        lock (_gate) { return Task.FromResult(_brains.ContainsKey(brainScopeId)); }
    }

    private Caller Stamped() => _callers.Current ?? throw new UnauthorizedAccessException("identity@1: the call carries no caller.");

    private BrainDirectory BrainLocked(string brainId)
    {
        if (!_brains.TryGetValue(brainId, out var brain))
        {
            brain = new BrainDirectory { BrainId = brainId };
            _brains[brainId] = brain;
        }
        return brain;
    }
}
