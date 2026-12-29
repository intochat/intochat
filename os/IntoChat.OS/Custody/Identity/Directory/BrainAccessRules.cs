using IntoChat.Access;
using IntoChat.Capabilities;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Identity.Directory;

internal static class BrainAccessRules
{
    public static bool IsOwnedBy(string brainId, Member? owner, Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!DigitalBrain.BrainId.IsValid(brainId)
            || !string.Equals(caller.Brain.Value, brainId, StringComparison.Ordinal)
            || caller.RemoteVerified
            || caller.Conversation is not null)
        {
            return false;
        }

        if (caller.IsOwnerPresent)
        {
            return owner is not null
                && !AppPrincipal.IsApp(caller.For?.Principal)
                && string.Equals(owner.PrincipalId, caller.For?.Principal, StringComparison.Ordinal);
        }

        return caller.Actor is Actor.Person { Principal: { Length: > 0 } p }
            && !AppPrincipal.IsApp(p)
            && caller.Agency is Agency.Direct or Agency.OwnerSurface
            && string.Equals(owner?.PrincipalId, p, StringComparison.Ordinal);
    }

    public static void RequireOwner(string brainId, Member? owner, Caller caller)
    {
        if (!IsOwnedBy(brainId, owner, caller))
        {
            throw new UnauthorizedAccessException(
                $"{caller.For?.Principal ?? caller.Actor.GetType().Name} is not the owner of {brainId}.");
        }
    }

    public static (CallDecision Decision, Grant[]? UpdatedGrants) Authorize(
        Grant[] grants,
        Caller caller,
        CallRequest request)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        if (caller.Actor is Actor.Person) { return (CallDecision.Allow(), null); }
        if (caller.Actor is not Actor.App app)
        {
            return (CallDecision.Deny(CallDenial.MissingGrant, $"a {caller.Actor.GetType().Name} caller holds no grants"), null);
        }

        HashSet<int>? consumed = null;
        foreach (var type in request.SemanticTypeIds)
        {
            var idx = Array.FindIndex(grants, g => g.Covers(app.Key, type, caller.Brain.Value, caller.Conversation));
            if (idx < 0)
            {
                return (CallDecision.Deny(CallDenial.MissingGrant, $"app {app.Key} has no grant for {type}"), null);
            }

            if (grants[idx].Mode == GrantMode.Once) { (consumed ??= []).Add(idx); }
        }

        if (consumed is null) { return (CallDecision.Allow(), null); }
        var updated = (Grant[])grants.Clone();
        foreach (var idx in consumed) { updated[idx] = updated[idx] with { Revoked = true }; }
        return (CallDecision.Allow() with { ConsumesOnce = true }, updated);
    }

    public static Grant[] RecordGrant(Grant[] grants, string brainId, Grant grant, DateTimeOffset grantedAt)
    {
        var workspaceId = string.IsNullOrWhiteSpace(grant.WorkspaceId) ? brainId : grant.WorkspaceId;
        var stored = grant with { WorkspaceId = workspaceId, GrantedAt = grantedAt, Revoked = false };
        var remaining = grants.Where(e => !(e.AppId == stored.AppId
            && e.SemanticTypeId == stored.SemanticTypeId
            && e.Mode == stored.Mode
            && e.WorkspaceId == stored.WorkspaceId
            && e.ConversationId == stored.ConversationId));
        return [.. remaining, stored];
    }

    public static (Grant[] Grants, bool Changed) RevokeGrant(
        Grant[] grants,
        string brainId,
        string appId,
        string semanticTypeId,
        GrantMode mode)
    {
        var changed = false;
        var updated = new Grant[grants.Length];
        for (var i = 0; i < grants.Length; i++)
        {
            var g = grants[i];
            if (g.WorkspaceId == brainId && g.AppId == appId && g.SemanticTypeId == semanticTypeId && g.Mode == mode && !g.Revoked)
            {
                updated[i] = g with { Revoked = true };
                changed = true;
            }
            else
            {
                updated[i] = g;
            }
        }

        return (changed ? updated : grants, changed);
    }
}
