using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Identity.Local.Directory;
using IntoChat.OS.Modules.Identity.Grants;

namespace IntoChat.OS.Modules.Identity.Authority;

// The directory grain and the same-process mirror both decide through this, so a mirrored allow cannot drift
// from the authority that persists.
internal static class BrainAuthorityDecisions
{
    public static CallDecision? Decide(DirectoryBrainSnapshot state, Caller? caller, CallRequest request)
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

        return CapabilityGrantPolicy.Evaluate(caller, request, person is null ? null : Member(state, person.Principal), state.Grants);
    }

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

    // A target names its brain first ({brain}/...) or, for a plain neuron, after its type ({type}/{brain}/...).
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

    // Grants are owner-declared, so the brain whose grants decide a call is the target's (falling back to the
    // caller's own brain for system-brain targets or when the target names none).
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
