using System.Collections.Concurrent;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Identity.Local.Directory;

namespace IntoChat.OS.Modules.Identity.Authority;

// Last authority state whose write succeeded in this process. A miss falls back to DirectoryNeuron.
internal sealed class AuthorityMirror : IDirectoryChangeObserver
{
    private readonly ConcurrentDictionary<string, DirectoryBrainSnapshot> _states = new(StringComparer.Ordinal);

    public void OnDirectoryChanged(DirectoryState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        foreach (var brain in state.Brains)
        {
            if (brain.BrainId.Length > 0)
            {
                Publish(brain.BrainId, state.SnapshotOf(brain.BrainId));
            }
        }
    }

    public void OnBrainChanged(string brainId, DirectoryBrainSnapshot snapshot)
        => Publish(brainId, snapshot);

    public void Publish(string brainScopeId, DirectoryBrainSnapshot state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainScopeId);
        ArgumentNullException.ThrowIfNull(state);
        _states[brainScopeId] = state;
    }

    public void Remove(string brainScopeId)
    {
        if (string.IsNullOrWhiteSpace(brainScopeId)) { return; }
        _states.TryRemove(brainScopeId, out _);
    }

    public (bool Decided, CallDecision? Decision) TryDecide(Caller? caller, CallRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (caller is null) { return (false, null); }
        var brainId = caller.Brain.Value;
        if (string.IsNullOrWhiteSpace(brainId)) { return (false, null); }
        if (!_states.TryGetValue(brainId, out var state))
        {
            var accountId = caller.For?.Account;
            if (string.IsNullOrWhiteSpace(accountId)) { return (false, null); }
            var scope = BrainScope.Create(accountId, brainId).Id;
            if (!_states.TryGetValue(scope, out state)) { return (false, null); }
        }

        var grantsBrain = BrainAuthorityDecisions.GrantsBrainOf(caller, request);
        if (!string.Equals(grantsBrain, state.BrainId, StringComparison.Ordinal))
        {
            if (!_states.TryGetValue(grantsBrain, out var grantsState)) { return (false, null); }
            state = state with { Grants = grantsState.Grants };
        }

        return (true, BrainAuthorityDecisions.Decide(state, caller, request));
    }
}
