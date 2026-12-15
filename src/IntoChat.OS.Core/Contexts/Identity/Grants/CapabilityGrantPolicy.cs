using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using HostAppRef = IntoChat.OS.Host.Primitives.AppRef;

namespace IntoChat.OS.Modules.Identity.Grants;

// Typed capability grant policy: non-app first-party callers in their own brain pass on non-[Internal]/non-[PersonOnly]
// contracts; Actor.App callers require an own-app target or an active owner-declared grant in the target brain.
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
            || IsSecretTypeName(call.Contract.Namespace);

    public static bool IsSecretTypeName(string? @namespace)
        => @namespace is not null
            && (@namespace.StartsWith("DigitalBrain.Capabilities.Secrets", StringComparison.Ordinal)
                || @namespace.StartsWith("DigitalBrain.Capabilities.Connections.Sealing", StringComparison.Ordinal)
                || @namespace.StartsWith("DigitalBrain.Identity.Local.Vault", StringComparison.Ordinal));

    public static CallDecision? Evaluate(Caller? caller, CallRequest request, Member? member, IReadOnlyList<Grant> grants)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (caller is null)
        {
            return CallDecision.Deny(CallDenial.NotAuthenticated, "The request carries no caller.");
        }

        if (caller.Actor is Actor.Kernel)
        {
            return CallDecision.Allow();
        }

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

        if (caller.Actor is not Actor.App app)
        {
            return CallDecision.Allow();
        }

        var target = StripPrefix(request.TargetNeuron);
        if (IsOwnAppTarget(caller.Brain, app.Key, target))
        {
            return CallDecision.Allow();
        }

        var targetBrain = !string.IsNullOrWhiteSpace(request.TargetScope) ? request.TargetScope : caller.Brain.Value;
        var contractTarget = ContractTarget(request.Operation, target, targetBrain);
        var grantee = AppPrincipal.Id(app.Key);

        if (request.SemanticTypeIds.Count == 0)
        {
            if (IsGranted(GrantRelations.Run, target, grantee, targetBrain, grants, caller.Conversation)
                || (contractTarget is not null && IsGranted(GrantRelations.Run, contractTarget, grantee, targetBrain, grants, caller.Conversation))
                || IsImplicitCliTarget(app.Key, caller.Brain.Value, targetBrain, target, grants))
            {
                return CallDecision.Allow();
            }

            return CallDecision.Deny(CallDenial.MissingGrant, $"Caller '{app.Key}' requires a valid grant or binding to access '{request.TargetNeuron}'.");
        }

        foreach (var semanticTypeId in request.SemanticTypeIds)
        {
            if (!IsGranted(semanticTypeId, target, grantee, targetBrain, grants, caller.Conversation))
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
        string? conversationId = null)
    {
        if (grants is null || grants.Count == 0 || string.IsNullOrWhiteSpace(relation) || string.IsNullOrWhiteSpace(targetBrain))
        {
            return false;
        }

        var cleanTarget = StripPrefix(target);
        var now = DateTimeOffset.UtcNow;
        var expectedOwner = "brain:" + targetBrain;

        foreach (var rawGrant in grants)
        {
            if (rawGrant.Revoked || (rawGrant.Expires is { } expires && expires <= now))
            {
                continue;
            }

            var grant = Grant.Normalize(rawGrant);
            var scopeMatches = string.Equals(grant.Scope, relation, StringComparison.Ordinal)
                || (string.Equals(grant.Scope, "*", StringComparison.Ordinal) && !GrantRelations.IsUseVia(relation));
            if (!scopeMatches || !string.Equals(grant.Grantee, grantee, StringComparison.Ordinal)
                || !string.Equals(grant.Owner, expectedOwner, StringComparison.Ordinal))
            {
                continue;
            }

            var grantTarget = StripPrefix(grant.Target);
            var targetMatches = string.Equals(grantTarget, "*", StringComparison.Ordinal)
                || string.Equals(grantTarget, cleanTarget, StringComparison.Ordinal)
                || (grantTarget.EndsWith("/*", StringComparison.Ordinal)
                    && cleanTarget.StartsWith(grantTarget[..^1], StringComparison.Ordinal));
            if (!targetMatches)
            {
                continue;
            }

            if (grant.Mode is GrantMode.Always or GrantMode.Once
                || (grant.Mode == GrantMode.ThisChat && conversationId is { Length: > 0 } && string.Equals(grant.ConversationId, conversationId, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsOwnAppTarget(BrainId brain, string appKey, string target)
    {
        var hasAppRef = HostAppRef.TryParse(appKey, out var parsed) || HostAppRef.TryOf(brain, appKey, out parsed);
        var normalizedKey = hasAppRef ? parsed.Key : appKey;
        var shortName = hasAppRef ? parsed.Name : appKey;
        return MatchesSegmentPrefix(target, normalizedKey)
            || MatchesSegmentPrefix(target, $"apps.app2/{normalizedKey}")
            || string.Equals(target, $"runtime.session/{brain.Value}/csharp/{shortName}", StringComparison.Ordinal)
            || string.Equals(target, $"runtime.session/{brain.Value}/csharp/{appKey}", StringComparison.Ordinal);
    }

    private static bool IsImplicitCliTarget(string appKey, string callerBrain, string targetBrain, string target, IReadOnlyList<Grant> grants)
    {
        if (!string.Equals(appKey, CallerApps.Cli, StringComparison.Ordinal)
            || !string.Equals(callerBrain, targetBrain, StringComparison.Ordinal)
            || grants.Any(g => string.Equals(Grant.Normalize(g).Grantee, AppPrincipal.Id(CallerApps.Cli), StringComparison.Ordinal)))
        {
            return false;
        }

        var prefix = target.IndexOf('/', StringComparison.Ordinal);
        if (prefix <= 0) { return false; }
        var type = target[..prefix];
        return type is "runs" or "flows" or "app.run" or "workflow.run" or "flow.code-orchestration"
            && target[(prefix + 1)..].StartsWith(callerBrain + "/", StringComparison.Ordinal);
    }

    private static string? ContractTarget(string? operation, string target, string targetBrain)
    {
        if (string.IsNullOrWhiteSpace(operation)) { return null; }
        var lastDot = operation.LastIndexOf('.');
        var contractName = lastDot > 0 ? operation[..lastDot] : operation;
        if (string.IsNullOrEmpty(contractName) || string.Equals(contractName, "DigitalBrain.Signal", StringComparison.Ordinal))
        {
            return null;
        }

        var marker = $"/{targetBrain}/";
        var idx = target.IndexOf(marker, StringComparison.Ordinal);
        if (idx <= 0) { return null; }
        var key = target[(idx + marker.Length)..];
        return $"{contractName}/{targetBrain}/{key}";
    }

    private static bool MatchesSegmentPrefix(string value, string prefix)
        => string.Equals(value, prefix, StringComparison.Ordinal)
            || value.StartsWith(prefix + "/", StringComparison.Ordinal);

    private static string StripPrefix(string? value)
        => value is not null && value.StartsWith("neuron://", StringComparison.Ordinal) ? value["neuron://".Length..] : (value ?? "");
}
