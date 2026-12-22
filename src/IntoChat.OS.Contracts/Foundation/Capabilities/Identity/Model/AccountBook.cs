namespace DigitalBrain.Capabilities.Identity.Model;

using System.Collections.Immutable;
using DigitalBrain;

public sealed record PrincipalRecord
{
    public string PrincipalId { get; init; } = "";

    public Member? DefaultMembership { get; init; }

    public bool RegistrationComplete { get; init; }

    public PrincipalRecord() { }

    public PrincipalRecord(string principalId, Member? defaultMembership, bool registrationComplete = false)
    {
        PrincipalId = principalId;
        DefaultMembership = defaultMembership;
        RegistrationComplete = registrationComplete;
    }
}

public sealed record BrainCreation
{
    public string AccountId { get; init; } = "";

    public string OperationId { get; init; } = "";

    public required Member Member { get; init; }

    public BrainCreation() { }

    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public BrainCreation(string accountId, string operationId, Member member)
    {
        AccountId = accountId;
        OperationId = operationId;
        Member = member;
    }
}

public sealed record AccountBook
{
    public ImmutableArray<Account> Accounts { get; init; } = [];

    public ImmutableArray<PrincipalRecord> Principals { get; init; } = [];

    public ImmutableArray<BrainCreation> Operations { get; init; } = [];

    public Account? AccountOf(string accountId)
        => Accounts.FirstOrDefault(a => a.AccountId == accountId);

    public PrincipalRecord? PrincipalOf(string principalId)
        => Principals.FirstOrDefault(p => p.PrincipalId == principalId);

    public (AccountBook Next, Account Account, ImmutableArray<Signal> Facts) EnsureAccount(
        string accountId,
        string name,
        string ownerPrincipalId,
        DateTimeOffset createdAt,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        if (AccountOf(accountId) is { } existing)
        {
            return (this, existing, []);
        }

        var account = new Account
        {
            AccountId = accountId,
            Name = name,
            OwnerPrincipalId = ownerPrincipalId,
            CreatedAt = createdAt == default ? now : createdAt,
        };
        var next = this with { Accounts = Accounts.Add(account) };
        return (next, account, [new AccountEnsured(account)]);
    }

    public (AccountBook Next, BrainProvision Provision, ImmutableArray<Signal> Facts) CreateBrain(
        string accountId, string principalId, string operationId, string displayName, BrainKind kind, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        if (Operations.FirstOrDefault(op => op.AccountId == accountId && op.OperationId == operationId) is { } existing)
        {
            return (this, new BrainProvision(existing.Member, false), []);
        }
        var (bookWithAccount, _, accountFacts) = EnsureAccount(accountId, displayName, principalId, default, now);
        var brainId = $"brain-{Guid.NewGuid():N}";
        var owner = new Member { PrincipalId = principalId, AccountId = accountId, BrainId = brainId, Role = MemberRole.Owner, DisplayName = displayName, JoinedAt = now };
        var next = bookWithAccount with { Operations = bookWithAccount.Operations.Add(new BrainCreation(accountId, operationId, owner)) };
        ImmutableArray<Signal> facts = [.. accountFacts, new BrainCreated(brainId, accountId, kind), new MemberAdded(owner)];
        return (next, new BrainProvision(owner, true), facts);
    }

    public (AccountBook Next, BrainProvision Provision, ImmutableArray<Signal> Facts) RegisterPrincipal(string principalId, string displayName, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        if (PrincipalOf(principalId) is { RegistrationComplete: true, DefaultMembership: { } existing }) { return (this, new BrainProvision(existing, false), []); }
        var suffix = BrainId.IsValid($"brain-{principalId}") ? principalId : Guid.NewGuid().ToString("N");
        var accountId = $"account-{suffix}";
        var brainId = $"brain-{suffix}";
        var name = string.IsNullOrWhiteSpace(displayName) ? principalId : displayName;
        var (bookWithAccount, _, accountFacts) = EnsureAccount(accountId, name, principalId, now, now);
        var owner = new Member { PrincipalId = principalId, AccountId = accountId, BrainId = brainId, Role = MemberRole.Owner, DisplayName = name, JoinedAt = now };
        var remaining = bookWithAccount.Principals.Where(p => p.PrincipalId != principalId).ToImmutableArray();
        var next = bookWithAccount with { Principals = remaining.Add(new PrincipalRecord(principalId, owner, true)) };
        ImmutableArray<Signal> facts = [.. accountFacts, new BrainCreated(brainId, accountId, BrainKind.Personal), new MemberAdded(owner), new PrincipalRegistered(principalId, owner)];
        return (next, new BrainProvision(owner, true), facts);
    }

    public BrainProvision? CompleteRegistration(string principalId)
        => PrincipalOf(principalId) is { RegistrationComplete: true, DefaultMembership: { } member }
            ? new BrainProvision(member, false)
            : null;

    public bool IsRegistered(string principalId)
        => PrincipalOf(principalId)?.RegistrationComplete == true;
}
