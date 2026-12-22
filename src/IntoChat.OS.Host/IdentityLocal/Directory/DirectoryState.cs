using System.Collections.Immutable;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Identity.Model;

namespace DigitalBrain.Identity.Local.Directory;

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

public sealed record DirectoryBrainSnapshot
{
    public string BrainId { get; init; } = "";
    public string? AccountId { get; init; }
    public Member[] Members { get; init; } = [];
    public Grant[] Grants { get; init; } = [];
    public bool OwnerProvisioned { get; init; }
    public BrainKind Kind { get; init; }
}

public interface IDirectoryChangeObserver
{
    void OnDirectoryChanged(DirectoryState state);
    void OnBrainChanged(string brainId, DirectoryBrainSnapshot snapshot) { }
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

    internal Account? OwnerAccountOf(string brainId)
    {
        var accountId = BrainOf(brainId)?.AccountId ?? OwnerMemberOf(brainId)?.AccountId;
        return accountId is null ? null : AccountOf(accountId);
    }

    internal BrainDirectory Brain(string brainId)
    {
        var brain = BrainOf(brainId);
        var accountId = brain?.AccountId ?? OwnerMemberOf(brainId)?.AccountId ?? "";
        return new BrainDirectory
        {
            BrainId = brainId,
            AccountId = accountId,
            Kind = brain?.Kind ?? BrainKind.Personal,
            Members = [.. Members.Where(m => m.BrainId == brainId)],
            Grants = [.. Grants.Where(g => g.WorkspaceId == brainId)],
        };
    }

    internal DirectoryState With(BrainDirectory brain)
    {
        var otherMembers = Members.Where(m => m.BrainId != brain.BrainId);
        var otherGrants = Grants.Where(g => g.WorkspaceId != brain.BrainId);
        var brains = Brains.Any(b => b.BrainId == brain.BrainId)
            ? Brains
            : [.. Brains, new BrainRow { BrainId = brain.BrainId, AccountId = brain.AccountId, Kind = brain.Kind }];
        return this with { Brains = brains, Members = [.. otherMembers, .. brain.Members], Grants = [.. otherGrants, .. brain.Grants] };
    }

    internal AccountBook ToAccountBook() => new() { Accounts = [.. Accounts], Principals = [.. Principals], Operations = [.. Operations] };
    internal DirectoryState With(AccountBook book) => this with { Accounts = [.. book.Accounts], Principals = [.. book.Principals], Operations = [.. book.Operations] };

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
    public static (AccountBook Book, string AccountId, ImmutableArray<Signal> Facts) EnsureClaimAccount(DirectoryState state, PrincipalRecord? existingPrincipal, string principalId, string displayName, DateTimeOffset now)
    {
        var book = state.ToAccountBook();
        if (existingPrincipal?.DefaultMembership is { } existingDefault)
        {
            var (nextBook, _, facts) = book.EnsureAccount(existingDefault.AccountId, existingDefault.DisplayName, principalId, existingDefault.JoinedAt, now);
            return (nextBook, existingDefault.AccountId, facts);
        }
        var accountId = Guid.NewGuid().ToString("N");
        var (createdBook, _, createdFacts) = book.EnsureAccount(accountId, displayName, principalId, now, now);
        return (createdBook, accountId, createdFacts);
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
