using System.Collections.Immutable;
using DigitalBrain;
using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Identity.Model;

public sealed record BrainDirectory
{
    public required string BrainId { get; init; }
    public string AccountId { get; init; } = "";
    public BrainKind Kind { get; init; } = BrainKind.Personal;
    public ImmutableArray<Member> Members { get; init; } = [];
    public ImmutableArray<Grant> Grants { get; init; } = [];
    public Member? Owner => Members.FirstOrDefault(m => m.Role == MemberRole.Owner);

    public Member? MemberOf(string principalId) => Members.FirstOrDefault(m => m.PrincipalId == principalId);

    public bool OwnedBy(Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!DigitalBrain.BrainId.IsValid(BrainId) || !string.Equals(caller.Brain.Value, BrainId, StringComparison.Ordinal)
            || caller.RemoteVerified || caller.Conversation is not null)
        {
            return false;
        }
        if (caller.IsOwnerPresent)
        {
            return Owner is not null && !AppPrincipal.IsApp(caller.For?.Principal) && string.Equals(Owner.PrincipalId, caller.For?.Principal, StringComparison.Ordinal);
        }
        return caller.Actor is Actor.Person { Principal: { Length: > 0 } p }
            && !AppPrincipal.IsApp(p) && caller.Agency is Agency.Direct or Agency.OwnerSurface && string.Equals(Owner?.PrincipalId, p, StringComparison.Ordinal);
    }

    public Outcome<BrainDirectory> AddMember(Caller by, Member member, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(by);
        ArgumentNullException.ThrowIfNull(member);
        if (!OwnedBy(by)) { return new Outcome<BrainDirectory>(this, [], Refusal.NotOwner); }
        if (MemberOf(member.PrincipalId) is not null) { return new Outcome<BrainDirectory>(this, [], Refusal.None); }
        if (member.Role == MemberRole.Owner) { throw new InvalidOperationException($"Brain {BrainId} already has an owner."); }
        var added = member with { JoinedAt = member.JoinedAt == default ? now : member.JoinedAt };
        return new Outcome<BrainDirectory>(this with { Members = Members.Add(added) }, [new MemberAdded(added)], Refusal.None);
    }

    public Outcome<BrainDirectory> RemoveMember(Caller by, string accountId)
    {
        ArgumentNullException.ThrowIfNull(by);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        if (!OwnedBy(by)) { return new Outcome<BrainDirectory>(this, [], Refusal.NotOwner); }
        if (Members.Any(m => m.AccountId == accountId && m.Role == MemberRole.Owner)) { return new Outcome<BrainDirectory>(this, [], Refusal.OwnerStays); }
        var toRemove = Members.Where(m => m.AccountId == accountId).ToImmutableArray();
        if (toRemove.IsEmpty) { return new Outcome<BrainDirectory>(this, [], Refusal.None); }
        var remaining = Members.Where(m => m.AccountId != accountId).ToImmutableArray();
        return new Outcome<BrainDirectory>(this with { Members = remaining }, [.. toRemove.Select(m => (Signal)new MemberRemoved(BrainId, m.PrincipalId, m.AccountId))], Refusal.None);
    }

    public Outcome<BrainDirectory> RemovePrincipal(Caller by, string principalId)
    {
        ArgumentNullException.ThrowIfNull(by);
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        if (!OwnedBy(by)) { return new Outcome<BrainDirectory>(this, [], Refusal.NotOwner); }
        var target = MemberOf(principalId);
        if (target is null) { return new Outcome<BrainDirectory>(this, [], Refusal.None); }
        if (target.Role == MemberRole.Owner) { return new Outcome<BrainDirectory>(this, [], Refusal.OwnerStays); }
        var remaining = Members.Where(m => m.PrincipalId != principalId).ToImmutableArray();
        return new Outcome<BrainDirectory>(this with { Members = remaining }, [new MemberRemoved(BrainId, target.PrincipalId, target.AccountId)], Refusal.None);
    }

    public Outcome<BrainDirectory> RecordGrant(Caller by, Grant grant, DateTimeOffset grantedAt)
    {
        ArgumentNullException.ThrowIfNull(by);
        ArgumentNullException.ThrowIfNull(grant);
        if (!OwnedBy(by)) { return new Outcome<BrainDirectory>(this, [], Refusal.NotOwner); }
        var brainId = string.IsNullOrWhiteSpace(grant.WorkspaceId) ? BrainId : grant.WorkspaceId;
        var stored = grant with { WorkspaceId = brainId, GrantedAt = grantedAt, Revoked = false };
        var remaining = Grants.Where(e => !(e.AppId == stored.AppId && e.SemanticTypeId == stored.SemanticTypeId
            && e.Mode == stored.Mode && e.WorkspaceId == stored.WorkspaceId && e.ConversationId == stored.ConversationId)).ToImmutableArray();
        return new Outcome<BrainDirectory>(this with { Grants = remaining.Add(stored) }, [new GrantRecorded(stored)], Refusal.None);
    }

    public Outcome<BrainDirectory> RevokeGrant(Caller by, string appId, string semanticTypeId, GrantMode mode)
    {
        ArgumentNullException.ThrowIfNull(by);
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentException.ThrowIfNullOrWhiteSpace(semanticTypeId);
        if (!OwnedBy(by)) { return new Outcome<BrainDirectory>(this, [], Refusal.NotOwner); }
        var changed = false;
        var builder = ImmutableArray.CreateBuilder<Grant>(Grants.Length);
        var facts = ImmutableArray.CreateBuilder<Signal>();
        foreach (var grant in Grants)
        {
            if (grant.WorkspaceId == BrainId && grant.AppId == appId && grant.SemanticTypeId == semanticTypeId && grant.Mode == mode && !grant.Revoked)
            {
                builder.Add(grant with { Revoked = true });
                facts.Add(new GrantRevoked(BrainId, appId, semanticTypeId, mode));
                changed = true;
            }
            else { builder.Add(grant); }
        }
        return changed ? new Outcome<BrainDirectory>(this with { Grants = builder.ToImmutable() }, facts.ToImmutable(), Refusal.None) : new Outcome<BrainDirectory>(this, [], Refusal.None);
    }

    public (Outcome<BrainDirectory> Outcome, CallDecision Decision) Authorize(Caller caller, CallRequest request)
        => BrainDirectoryAuthorization.Authorize(this, caller, request);
}
