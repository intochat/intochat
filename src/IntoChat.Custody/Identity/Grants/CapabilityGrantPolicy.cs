using DigitalBrain;
using IntoChat.Access;
using IntoChat.Capabilities;
using IntoChat.Capabilities.Identity;
using HostAppRef = IntoChat.Host.Primitives.AppRef;

namespace IntoChat.Modules.Identity.Grants;

internal static class CapabilityGrantPolicy
{
    public static bool IsAppCaller(Caller? caller)
        => caller is not null && (caller.Actor is Actor.App || (caller.Actor is Actor.Person person && AppPrincipal.IsApp(person.Principal)));

    public static string? AppOf(Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.Actor switch
        {
            Actor.App app => app.Key,
            Actor.Agent => CallerApps.Assistant,
            _ => null,
        };
    }

    public static bool IsSecretContract(NeuronId target, AccessCall call)
        => string.Equals(target.Type, "identity.vault", StringComparison.Ordinal)
            || IsSecretContract(call.Contract);

    public static bool IsSecretContract(Type? contract)
        => contract is not null && contract.IsDefined(typeof(SecretAttribute), inherit: false);

    public static CallDecision? Evaluate(
        Caller? caller,
        CallRequest request,
        Member? member,
        IReadOnlyList<Grant> grants,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (caller is null) { return CallDecision.Deny(CallDenial.NotAuthenticated, "The request carries no caller."); }
        if (caller.Actor is Actor.Kernel) { return CallDecision.Allow(); }
        if (caller.Actor is Actor.Person appPerson && AppPrincipal.IsApp(appPerson.Principal))
        {
            return CallDecision.Deny(CallDenial.UntrustedCaller, "An app principal cannot act as a Person caller.");
        }

        if (caller.Actor is Actor.Person or Actor.Agent
            && (member is null || caller.For is not { } person || member.PrincipalId != person.Principal
                || member.AccountId != person.Account || member.BrainId != caller.Brain.Value))
        {
            return CallDecision.Deny(CallDenial.OutsideWorkspace, "The principal is not a member of this account and brain.");
        }

        return caller.Actor is Actor.App app
            ? EvaluateAppCaller(caller, app, request, grants, clock ?? TimeProvider.System)
            : CallDecision.Allow();
    }

    private static CallDecision EvaluateAppCaller(
        Caller caller,
        Actor.App app,
        CallRequest request,
        IReadOnlyList<Grant> grants,
        TimeProvider clock)
    {
        var target = StripPrefix(request.TargetNeuron);
        if (IsOwnAppTarget(caller.Brain, app.Key, target)) { return CallDecision.Allow(); }

        var targetBrain = !string.IsNullOrWhiteSpace(request.TargetScope) ? request.TargetScope : caller.Brain.Value;
        var grantee = AppPrincipal.Id(app.Key);

        if (request.SemanticTypeIds.Count == 0)
        {
            var permitted = IsGranted(GrantRelations.Run, target, grantee, targetBrain, grants, caller.Conversation, clock);
            return permitted
                ? CallDecision.Allow()
                : CallDecision.Deny(CallDenial.MissingGrant, $"Caller '{app.Key}' requires a valid grant or binding to access '{request.TargetNeuron}'.");
        }

        foreach (var semanticTypeId in request.SemanticTypeIds)
        {
            if (!IsGranted(semanticTypeId, target, grantee, targetBrain, grants, caller.Conversation, clock))
            {
                return CallDecision.Deny(CallDenial.MissingGrant, $"No grant for semantic type '{semanticTypeId}'. The value is treated as missing.");
            }
        }

        return CallDecision.Allow();
    }

    internal static bool IsGranted(
        string relation,
        string target,
        string grantee,
        string targetBrain,
        IReadOnlyList<Grant> grants,
        string? conversationId = null,
        TimeProvider? clock = null)
    {
        if (grants is null || grants.Count == 0 || string.IsNullOrWhiteSpace(relation) || string.IsNullOrWhiteSpace(targetBrain))
        {
            return false;
        }

        var cleanTarget = StripPrefix(target);
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var expectedOwner = "brain:" + targetBrain;
        foreach (var rawGrant in grants)
        {
            if (MatchesGrant(rawGrant, relation, cleanTarget, grantee, expectedOwner, now, conversationId)) { return true; }
        }

        return false;
    }

    private static bool MatchesGrant(
        Grant rawGrant,
        string relation,
        string cleanTarget,
        string grantee,
        string expectedOwner,
        DateTimeOffset now,
        string? conversationId)
    {
        if (rawGrant.Revoked || (rawGrant.Expires is { } expires && expires <= now)) { return false; }

        var grant = Grant.Normalize(rawGrant);
        var scopeMatches = string.Equals(grant.Scope, relation, StringComparison.Ordinal)
            || (string.Equals(grant.Scope, "*", StringComparison.Ordinal) && !GrantRelations.IsUseVia(relation));
        if (!scopeMatches
            || !string.Equals(grant.Grantee, grantee, StringComparison.Ordinal)
            || !string.Equals(grant.Owner, expectedOwner, StringComparison.Ordinal))
        {
            return false;
        }

        var grantTarget = StripPrefix(grant.Target);
        var targetMatches = string.Equals(grantTarget, "*", StringComparison.Ordinal)
            || string.Equals(grantTarget, cleanTarget, StringComparison.Ordinal)
            || (grantTarget.EndsWith("/*", StringComparison.Ordinal) && cleanTarget.StartsWith(grantTarget[..^1], StringComparison.Ordinal));
        if (!targetMatches) { return false; }

        return grant.Mode is GrantMode.Always or GrantMode.Once
            || (grant.Mode == GrantMode.ThisChat && conversationId is { Length: > 0 } && string.Equals(grant.ConversationId, conversationId, StringComparison.Ordinal));
    }

    private static bool IsOwnAppTarget(BrainId brain, string appKey, string target)
    {
        var hasAppRef = HostAppRef.TryParse(appKey, out var parsed) || HostAppRef.TryOf(brain, appKey, out parsed);
        var normalizedKey = hasAppRef ? parsed.Key : appKey;
        return MatchesSegmentPrefix(target, normalizedKey);
    }

    private static bool MatchesSegmentPrefix(string value, string prefix)
        => string.Equals(value, prefix, StringComparison.Ordinal) || value.StartsWith(prefix + "/", StringComparison.Ordinal);

    private static string StripPrefix(string? value)
        => value is not null && value.StartsWith("neuron://", StringComparison.Ordinal) ? value["neuron://".Length..] : (value ?? "");
}
