using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities;
using IntoChat.Capabilities.Connections;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Directory;
using HostAppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;

namespace IntoChat.Identity.Authority;

internal static class BrainAuthorityDecisions
{
    public static CallDecision? Decide(DirectoryBrainSnapshot state, Caller? caller, CallRequest request, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(request);
        if (caller is null)
        {
            return CallDecision.Deny(CallDenial.NotAuthenticated, "The request carries no caller.");
        }

        var brain = caller.Brain.Value;
        var person = caller.For;
        var circleMember = state.Kind == BrainKind.Circle && person is not null && Member(state, person.Principal)?.AccountId == person.Account;
        var sameBrainSystem = caller.Actor is Actor.Scheduler or Actor.Module && state.BrainId == brain;
        if ((!sameBrainSystem && (person is null || state.AccountId != person.Account) && !circleMember) || state.BrainId != brain)
        {
            return CallDecision.Deny(CallDenial.OutsideWorkspace, "The target scope does not match this brain.");
        }

        return EvaluateGrants(caller, request, person is null ? null : Member(state, person.Principal), state.Grants, clock);
    }

    internal static CallDecision EvaluateGrants(
        Caller caller,
        CallRequest request,
        Member? member,
        IReadOnlyList<Grant> grants,
        TimeProvider? clock = null)
    {
        if (caller.Actor is Actor.Kernel) { return CallDecision.Allow(); }
        if (caller.Actor is Actor.Person && caller.IsApp)
        {
            return CallDecision.Deny(CallDenial.UntrustedCaller, "An app principal cannot act as a Person caller.");
        }

        if (caller.Actor is Actor.Person or Actor.Agent
            && (member is null || caller.For is not { } person || member.PrincipalId != person.Principal
                || member.AccountId != person.Account || member.BrainId != caller.Brain.Value))
        {
            return CallDecision.Deny(CallDenial.OutsideWorkspace, "The principal is not a member of this account and brain.");
        }

        if (caller.Actor is not Actor.App app) { return CallDecision.Allow(); }

        var target = StripPrefix(request.TargetNeuron);
        if (IsOwnAppTarget(caller.Brain, app.Key, target)) { return CallDecision.Allow(); }

        var targetBrain = !string.IsNullOrWhiteSpace(request.TargetScope) ? request.TargetScope : caller.Brain.Value;
        var grantee = AppPrincipal.Id(app.Key);
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var expectedOwner = "brain:" + targetBrain;

        foreach (var raw in grants)
        {
            if (raw.Revoked || (raw.Expires is { } exp && exp <= now)) { continue; }
            var grant = Grant.Normalize(raw);
            if ((grant.Scope == GrantRelations.Run || grant.Scope == "*")
                && string.Equals(grant.Grantee, grantee, StringComparison.Ordinal)
                && string.Equals(grant.Owner, expectedOwner, StringComparison.Ordinal)
                && MatchesTarget(StripPrefix(grant.Target), target))
            {
                return CallDecision.Allow();
            }
        }

        return CallDecision.Deny(CallDenial.MissingGrant, $"Caller '{app.Key}' requires a valid grant to access '{request.TargetNeuron}'.");
    }

    private static bool MatchesTarget(string grantTarget, string cleanTarget)
        => string.Equals(grantTarget, "*", StringComparison.Ordinal)
            || string.Equals(grantTarget, cleanTarget, StringComparison.Ordinal)
            || (grantTarget.EndsWith("/*", StringComparison.Ordinal) && cleanTarget.StartsWith(grantTarget[..^1], StringComparison.Ordinal));

    private static bool IsOwnAppTarget(BrainId brain, string appKey, string target)
    {
        var hasAppRef = HostAppRef.TryParse(appKey, out var parsed) || HostAppRef.TryOf(brain, appKey, out parsed);
        var normalizedKey = hasAppRef ? parsed.Key : appKey;
        return string.Equals(target, normalizedKey, StringComparison.Ordinal)
            || target.StartsWith(normalizedKey + "/", StringComparison.Ordinal);
    }

    private static string StripPrefix(string? value)
        => value is not null && value.StartsWith("neuron://", StringComparison.Ordinal) ? value["neuron://".Length..] : (value ?? "");

    public static async Task<CallDecision?> Authorize(
        Caller? caller,
        CallRequest request,
        Func<string, string, Task<DirectoryBrainSnapshot>> authorityOf)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(authorityOf);
        if (caller is null) { return CallDecision.Deny(CallDenial.NotAuthenticated, "The request carries no caller."); }
        var grantsBrain = GrantsBrainOf(caller, request);
        var state = await authorityOf(caller.Brain.Value, grantsBrain).ConfigureAwait(false);
        return Decide(state, caller, request);
    }

    internal static bool InBrain(string target, string brainId)
    {
        if (string.Equals(target, "*", StringComparison.Ordinal)) { return true; }
        var clean = target.StartsWith("neuron://", StringComparison.Ordinal) ? target["neuron://".Length..] : target;
        if (NeuronId.TryParse(clean, out var nid) && string.Equals(nid.Brain.Value, brainId, StringComparison.Ordinal)) { return true; }
        if (ConnectionKeys.TryParse(clean, out var conn) && string.Equals(conn.BrainId, brainId, StringComparison.Ordinal)) { return true; }
        if (clean.StartsWith(brainId + "/", StringComparison.Ordinal)) { return true; }
        var slash = clean.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 && clean[(slash + 1)..].StartsWith(brainId + "/", StringComparison.Ordinal);
    }

    internal static string GrantsBrainOf(Caller? caller, CallRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return GrantsBrainOf(caller?.Brain.Value ?? "", request.TargetNeuron, request.TargetScope);
    }

    internal static string GrantsBrainOf(string callerBrain, string targetNeuron, string? targetScope)
    {
        if (!string.IsNullOrWhiteSpace(targetScope))
        {
            return (targetScope is ['@', ..] || string.Equals(targetScope, "system", StringComparison.Ordinal)) && !string.IsNullOrWhiteSpace(callerBrain)
                ? callerBrain
                : targetScope;
        }

        if (string.IsNullOrWhiteSpace(targetNeuron)) { return callerBrain; }
        var clean = targetNeuron.StartsWith("neuron://", StringComparison.Ordinal) ? targetNeuron["neuron://".Length..] : targetNeuron;
        if (NeuronId.TryParse(clean, out var nid)) { return nid.Brain.Value; }
        if (ConnectionKeys.TryParse(clean, out var conn)) { return conn.BrainId; }
        var slash = clean.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && BrainId.IsValid(clean[..slash])) { return clean[..slash]; }
        return callerBrain;
    }

    private static Member? Member(DirectoryBrainSnapshot state, string principalId)
        => state.Members.FirstOrDefault(member => member.PrincipalId == principalId);
}
