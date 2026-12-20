using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Identity.Model;

namespace DigitalBrain.Testing.Conformance.Identity;

public sealed partial class InMemoryIdentityDirectory
{
    public Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken)
    {
        lock (_gate) { return Task.FromResult(_brains.TryGetValue(brainScopeId, out var brain) ? brain.MemberOf(principalId) : null); }
    }

    public Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentNullException.ThrowIfNull(member);

        lock (_gate)
        {
            var brain = BrainLocked(member.BrainId);
            var outcome = brain.AddMember(caller, member, _time.GetUtcNow());
            var nextBrain = outcome.OrThrow(caller, member.BrainId);
            _brains[member.BrainId] = nextBrain;
            return Task.FromResult(nextBrain.MemberOf(member.PrincipalId));
        }
    }

    public Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        lock (_gate)
        {
            var brain = BrainLocked(brainScopeId);
            var outcome = brain.RemoveMember(caller, accountId);
            _brains[brainScopeId] = outcome.OrThrow(caller, brainScopeId);
            return Task.CompletedTask;
        }
    }

    public Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        lock (_gate)
        {
            var brain = BrainLocked(brainScopeId);
            var outcome = brain.RemovePrincipal(caller, principalId);
            _brains[brainScopeId] = outcome.OrThrow(caller, brainScopeId);
            return Task.CompletedTask;
        }
    }

    public Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            var brain = BrainLocked(caller.Brain.Value);
            var (outcome, decision) = brain.Authorize(caller, request);
            _brains[caller.Brain.Value] = outcome.Next;
            return Task.FromResult<CallDecision?>(decision);
        }
    }

    public Task<IReadOnlyList<Grant>> ListGrants(string brainScopeId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var brain = BrainLocked(brainScopeId);
            return Task.FromResult<IReadOnlyList<Grant>>([.. brain.Grants.Where(g => !g.Revoked)]);
        }
    }

    public Task<Grant?> GrantAsOwner(Grant grant, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        ArgumentNullException.ThrowIfNull(grant);

        lock (_gate)
        {
            var brainId = string.IsNullOrWhiteSpace(grant.WorkspaceId) ? caller.Brain.Value : grant.WorkspaceId;
            var brain = BrainLocked(brainId);
            var outcome = brain.RecordGrant(caller, grant, _time.GetUtcNow());
            if (outcome.Refused == Refusal.NotOwner) { return Task.FromResult<Grant?>(null); }

            var nextBrain = outcome.OrThrow(caller, brainId);
            _brains[brainId] = nextBrain;
            var stored = nextBrain.Grants.FirstOrDefault(g => g.AppId == grant.AppId && g.SemanticTypeId == grant.SemanticTypeId && g.Mode == grant.Mode && g.WorkspaceId == brainId && !g.Revoked);
            return Task.FromResult(stored);
        }
    }

    public Task<bool> RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken)
    {
        var caller = Stamped();
        lock (_gate)
        {
            var brain = BrainLocked(caller.Brain.Value);
            var outcome = brain.RevokeGrant(caller, appId, semanticTypeId, mode);
            if (outcome.Refused == Refusal.NotOwner) { return Task.FromResult(false); }

            _brains[caller.Brain.Value] = outcome.OrThrow(caller, caller.Brain.Value);
            return Task.FromResult(true);
        }
    }

    public Task<SessionIssued> Issue(SessionRequest request, CancellationToken cancellationToken)
    {
        _ = Stamped();
        SessionClaims.Validate(request);

        lock (_gate)
        {
            var member = request.Member;
            var current = BrainLocked(member.BrainId).MemberOf(member.PrincipalId);
            if (current is null || current.AccountId != member.AccountId)
            {
                throw new InvalidOperationException($"{member.PrincipalId} is not a member of {member.BrainId}; no session is issued.");
            }

            var sessionId = $"session-{Guid.NewGuid():N}";
            var tokenHash = SessionBook.HashToken(sessionId);
            var expiresAt = _time.GetUtcNow() + (request.Lifetime ?? DefaultSessionLifetime);
            var (nextSessions, _, _) = _sessions.Start(tokenHash, member.BrainId, member.PrincipalId, expiresAt, _time.GetUtcNow());
            _sessions = nextSessions;
            return Task.FromResult(new SessionIssued(sessionId, expiresAt));
        }
    }

    public Task End(string sessionId, CancellationToken cancellationToken)
    {
        _ = Stamped();
        ArgumentNullException.ThrowIfNull(sessionId);

        lock (_gate)
        {
            var tokenHash = SessionBook.HashToken(sessionId);
            var (nextSessions, _) = _sessions.End(tokenHash);
            _sessions = nextSessions;
            return Task.CompletedTask;
        }
    }

    public Task<Member?> Validate(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);

        lock (_gate)
        {
            var tokenHash = SessionBook.HashToken(sessionId);
            var session = _sessions.Find(tokenHash, _time.GetUtcNow());
            return Task.FromResult(session is null ? null : BrainLocked(session.BrainId).MemberOf(session.PrincipalId));
        }
    }

    public IdentityProviderDescriptor Describe() => Descriptor;
}
