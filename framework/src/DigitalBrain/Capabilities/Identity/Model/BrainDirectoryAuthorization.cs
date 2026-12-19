using System.Collections.Immutable;
using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Identity.Model;

internal static class BrainDirectoryAuthorization
{
    public static (Outcome<BrainDirectory> Outcome, CallDecision Decision) Authorize(BrainDirectory directory, Caller caller, CallRequest request)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        if (caller.Actor is Actor.Person) { return (new Outcome<BrainDirectory>(directory, [], Refusal.None), CallDecision.Allow()); }
        if (caller.Actor is not Actor.App app)
        {
            return (new Outcome<BrainDirectory>(directory, [], Refusal.None), CallDecision.Deny(CallDenial.MissingGrant, $"a {caller.Actor.GetType().Name} caller holds no grants"));
        }
        var consumedIndices = MatchGrants(directory, caller, app, request, out var missingType);
        if (missingType is not null)
        {
            return (new Outcome<BrainDirectory>(directory, [], Refusal.None), CallDecision.Deny(CallDenial.MissingGrant, $"app {app.Key} has no grant for {missingType}"));
        }
        if (consumedIndices.Count == 0) { return (new Outcome<BrainDirectory>(directory, [], Refusal.None), CallDecision.Allow()); }
        return SpendOnceGrants(directory, consumedIndices);
    }

    private static HashSet<int> MatchGrants(BrainDirectory directory, Caller caller, Actor.App app, CallRequest request, out string? missingType)
    {
        var consumedIndices = new HashSet<int>();
        foreach (var type in request.SemanticTypeIds)
        {
            var matchedIndex = -1;
            for (var i = 0; i < directory.Grants.Length; i++)
            {
                if (directory.Grants[i].Covers(app.Key, type, caller.Brain.Value, caller.Conversation)) { matchedIndex = i; break; }
            }
            if (matchedIndex < 0) { missingType = type; return consumedIndices; }
            if (directory.Grants[matchedIndex].Mode == GrantMode.Once) { consumedIndices.Add(matchedIndex); }
        }
        missingType = null;
        return consumedIndices;
    }

    private static (Outcome<BrainDirectory> Outcome, CallDecision Decision) SpendOnceGrants(BrainDirectory directory, HashSet<int> consumedIndices)
    {
        var builder = ImmutableArray.CreateBuilder<Grant>(directory.Grants.Length);
        var facts = ImmutableArray.CreateBuilder<Signal>();
        for (var i = 0; i < directory.Grants.Length; i++)
        {
            if (consumedIndices.Contains(i))
            {
                var consumed = directory.Grants[i];
                builder.Add(consumed with { Revoked = true });
                facts.Add(new GrantConsumed(consumed.WorkspaceId, consumed.AppId, consumed.SemanticTypeId));
            }
            else { builder.Add(directory.Grants[i]); }
        }
        return (new Outcome<BrainDirectory>(directory with { Grants = builder.ToImmutable() }, facts.ToImmutable(), Refusal.None), CallDecision.Allow() with { ConsumesOnce = true });
    }
}
