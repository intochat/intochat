using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Directory;

namespace IntoChat.Identity.Authority;

internal static class DefaultOwner
{
    public const string Login = "owner";
}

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
        if (!string.IsNullOrWhiteSpace(brainScopeId))
        {
            _states.TryRemove(brainScopeId, out _);
        }
    }

    public (bool Decided, CallDecision? Decision) TryDecide(Caller? caller, CallRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (caller is null || string.IsNullOrWhiteSpace(caller.Brain.Value)) { return (false, null); }
        if (!TryResolveState(caller, out var state)) { return (false, null); }

        var grantsBrain = BrainAuthorityDecisions.GrantsBrainOf(caller, request);
        if (!string.Equals(grantsBrain, state!.BrainId, StringComparison.Ordinal))
        {
            if (!_states.TryGetValue(grantsBrain, out var grantsState)) { return (false, null); }
            state = state with { Grants = grantsState.Grants };
        }

        return (true, BrainAuthorityDecisions.Decide(state, caller, request));
    }

    private bool TryResolveState(Caller caller, out DirectoryBrainSnapshot? state)
    {
        var brainId = caller.Brain.Value;
        if (_states.TryGetValue(brainId, out state)) { return true; }

        var accountId = caller.For?.Account;
        if (string.IsNullOrWhiteSpace(accountId)) { return false; }

        return _states.TryGetValue(new BrainId(brainId).Value, out state);
    }
}
