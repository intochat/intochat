using System.Text.Json.Serialization;
using IntoChat.Capabilities.Identity;

namespace IntoChat.Host.Directory;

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

public sealed record BrainRow
{
    public string BrainId { get; init; } = "";
    public string AccountId { get; init; } = "";
    public BrainKind Kind { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Member[]? Members { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Grant[]? Grants { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? OwnerProvisioned { get; init; }
}

public interface IDirectoryChangeObserver
{
    void OnDirectoryChanged(DirectoryState state);
    void OnBrainChanged(string brainId, DirectoryBrainSnapshot snapshot) { }
}

[GenerateSerializer, Alias("identity.directory-brain-snapshot")]
public sealed record DirectoryBrainSnapshot
{
    [Id(0)] public string BrainId { get; init; } = "";
    [Id(1)] public string? AccountId { get; init; }
    [Id(2)] public Member[] Members { get; init; } = [];
    [Id(3)] public Grant[] Grants { get; init; } = [];
    [Id(4)] public bool OwnerProvisioned { get; init; }
    [Id(5)] public BrainKind Kind { get; init; }
}

public sealed record DirectoryState
{
    public Account[] Accounts { get; init; } = [];
    public PrincipalRecord[] Principals { get; init; } = [];
    public BrainRow[] Brains { get; init; } = [];
    public Member[] Members { get; init; } = [];
    public Grant[] Grants { get; init; } = [];
    public BrainCreation[] Operations { get; init; } = [];

    internal Account? AccountOf(string accountId) => Accounts.FirstOrDefault(a => a.AccountId == accountId);
    internal PrincipalRecord? PrincipalOf(string principalId) => Principals.FirstOrDefault(p => p.PrincipalId == principalId);
    internal BrainRow? BrainOf(string brainId) => Brains.FirstOrDefault(b => b.BrainId == brainId);
    internal Member? OwnerMemberOf(string brainId) => Members.FirstOrDefault(m => m.BrainId == brainId && m.Role == MemberRole.Owner);
    internal Member? MemberOf(string brainScopeId, string principalId) => Members.FirstOrDefault(m => m.BrainId == brainScopeId && m.PrincipalId == principalId);
    internal bool IsRegistered(string principalId) => PrincipalOf(principalId)?.RegistrationComplete == true;

    internal BrainProvision? CompleteRegistration(string principalId)
        => PrincipalOf(principalId) is { RegistrationComplete: true, DefaultMembership: { } member }
            ? new BrainProvision(member, false)
            : null;

    internal Account? OwnerAccountOf(string brainId)
    {
        var accountId = BrainOf(brainId)?.AccountId ?? OwnerMemberOf(brainId)?.AccountId;
        return accountId is null ? null : AccountOf(accountId);
    }

    internal (DirectoryState Next, bool Added) EnsureAccount(
        string accountId, string name, string ownerPrincipalId, DateTimeOffset createdAt, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        if (AccountOf(accountId) is not null) { return (this, false); }
        var account = new Account { AccountId = accountId, Name = name, OwnerPrincipalId = ownerPrincipalId, CreatedAt = createdAt == default ? now : createdAt };
        return (this with { Accounts = [.. Accounts, account] }, true);
    }

    internal (DirectoryState Next, BrainProvision Provision) CreateBrain(
        string accountId, string principalId, string operationId, string displayName, BrainKind kind, DateTimeOffset now)
    {
        if (Operations.FirstOrDefault(op => op.AccountId == accountId && op.OperationId == operationId) is { } existing)
        {
            return (this, new BrainProvision(existing.Member, false));
        }
        var (withAccount, _) = EnsureAccount(accountId, displayName, principalId, default, now);
        var brainId = $"brain-{Guid.NewGuid():N}";
        var owner = new Member { PrincipalId = principalId, AccountId = accountId, BrainId = brainId, Role = MemberRole.Owner, DisplayName = displayName, JoinedAt = now };
        var next = withAccount with
        {
            Operations = [.. withAccount.Operations, new BrainCreation(accountId, operationId, owner)],
            Brains = [.. withAccount.Brains, new BrainRow { BrainId = brainId, AccountId = accountId, Kind = kind }],
            Members = [.. withAccount.Members, owner],
        };
        return (next, new BrainProvision(owner, true));
    }

    internal (DirectoryState Next, BrainProvision Provision) RegisterPrincipal(string principalId, string displayName, DateTimeOffset now)
    {
        if (PrincipalOf(principalId) is { RegistrationComplete: true, DefaultMembership: { } existing })
        {
            return (this, new BrainProvision(existing, false));
        }
        var suffix = BrainId.IsValid($"brain-{principalId}") ? principalId : Guid.NewGuid().ToString("N");
        var accountId = $"account-{suffix}";
        var brainId = $"brain-{suffix}";
        var name = string.IsNullOrWhiteSpace(displayName) ? principalId : displayName;
        var (withAccount, _) = EnsureAccount(accountId, name, principalId, now, now);
        var owner = new Member { PrincipalId = principalId, AccountId = accountId, BrainId = brainId, Role = MemberRole.Owner, DisplayName = name, JoinedAt = now };
        var next = withAccount with
        {
            Principals = [.. withAccount.Principals.Where(p => p.PrincipalId != principalId), new PrincipalRecord(principalId, owner, true)],
            Brains = [.. withAccount.Brains, new BrainRow { BrainId = brainId, AccountId = accountId, Kind = BrainKind.Personal }],
            Members = [.. withAccount.Members, owner],
        };
        return (next, new BrainProvision(owner, true));
    }

    internal DirectoryState WithBrainGrants(string brainId, Grant[] brainGrants)
    {
        var otherGrants = Grants.Where(g => g.WorkspaceId != brainId);
        var brains = Brains.Any(b => b.BrainId == brainId)
            ? Brains
            : [.. Brains, new BrainRow { BrainId = brainId, AccountId = OwnerMemberOf(brainId)?.AccountId ?? "", Kind = BrainKind.Personal }];
        return this with { Brains = brains, Grants = [.. otherGrants, .. brainGrants] };
    }

    internal BrainEntry[] BrainsOf(string principalId)
        => [.. Members
            .Where(m => m.PrincipalId == principalId)
            .Select(m => m.BrainId)
            .Distinct(StringComparer.Ordinal)
            .Select(brainId => new BrainEntry(brainId, BrainOf(brainId)?.Kind ?? BrainKind.Personal))
            .OrderBy(entry => entry.Id, StringComparer.Ordinal)];

    public DirectoryBrainSnapshot SnapshotOf(string brainId)
    {
        var brain = BrainOf(brainId);
        var members = Members.Where(m => m.BrainId == brainId).ToArray();
        var owner = members.FirstOrDefault(m => m.Role == MemberRole.Owner);
        var accountId = !string.IsNullOrEmpty(brain?.AccountId) ? brain.AccountId : owner?.AccountId;
        return new DirectoryBrainSnapshot
        {
            BrainId = brainId,
            AccountId = accountId,
            Members = members,
            Grants = [.. Grants.Where(g => g.WorkspaceId == brainId && !g.Revoked)],
            OwnerProvisioned = owner is not null,
            Kind = brain?.Kind ?? BrainKind.Personal,
        };
    }
}

internal static class DirectoryClaimHelper
{
    public static (DirectoryState Next, string AccountId) EnsureClaimAccount(
        DirectoryState state, PrincipalRecord? existingPrincipal, string principalId, string displayName, DateTimeOffset now)
    {
        if (existingPrincipal?.DefaultMembership is { } existingDefault)
        {
            var (next, _) = state.EnsureAccount(existingDefault.AccountId, existingDefault.DisplayName, principalId, existingDefault.JoinedAt, now);
            return (next, existingDefault.AccountId);
        }
        var accountId = Guid.NewGuid().ToString("N");
        var (created, _) = state.EnsureAccount(accountId, displayName, principalId, now, now);
        return (created, accountId);
    }

    public static DirectoryState ApplyClaimState(DirectoryState next, string brainScopeId, string accountId, Member member, PrincipalRecord? existingPrincipal, Grant[]? carriedGrants, DateTimeOffset now)
    {
        var brains = next.BrainOf(brainScopeId) is null
            ? [.. next.Brains, new BrainRow { BrainId = brainScopeId, AccountId = accountId, Kind = BrainKind.Personal }]
            : next.Brains.Select(b => b.BrainId == brainScopeId && string.IsNullOrEmpty(b.AccountId) ? b with { AccountId = accountId } : b).ToArray();
        var members = next.Members.Where(m => !(m.BrainId == brainScopeId && m.PrincipalId == member.PrincipalId)).Append(member).ToArray();
        var grants = MergeCarriedGrants(next.Grants, brainScopeId, carriedGrants, now);
        var updatedPrincipal = new PrincipalRecord(member.PrincipalId, existingPrincipal?.DefaultMembership ?? member, registrationComplete: true);
        var principals = next.Principals.Where(p => !string.Equals(p.PrincipalId, member.PrincipalId, StringComparison.Ordinal)).Append(updatedPrincipal).ToArray();
        return next with { Brains = brains, Members = members, Grants = grants, Principals = principals };
    }

    private static Grant[] MergeCarriedGrants(Grant[] existing, string brainScopeId, Grant[]? carriedGrants, DateTimeOffset now)
    {
        if (carriedGrants is not { Length: > 0 }) { return existing; }
        var grants = existing.ToList();
        var brainGrants = grants.Where(g => g.WorkspaceId == brainScopeId).Select(Grant.Normalize).ToList();
        foreach (var normalized in carriedGrants.Select(Grant.Normalize))
        {
            if (brainGrants.Any(h => !h.Revoked && string.Equals(h.Grantee, normalized.Grantee, StringComparison.Ordinal) && string.Equals(h.Target, normalized.Target, StringComparison.Ordinal) && string.Equals(h.Scope, normalized.Scope, StringComparison.Ordinal))) { continue; }
            var stamped = normalized with { Owner = $"brain:{brainScopeId}", WorkspaceId = brainScopeId, GrantedAt = now, Revoked = false };
            brainGrants.Add(stamped);
            grants.Add(stamped);
        }
        return [.. grants];
    }

    public static bool SameCanonicalGrant(Grant left, Grant right)
        => string.Equals(left.Id, right.Id, StringComparison.Ordinal)
            || (string.Equals(left.Grantee, right.Grantee, StringComparison.Ordinal) && string.Equals(left.Target, right.Target, StringComparison.Ordinal) && string.Equals(left.Scope, right.Scope, StringComparison.Ordinal));
}
