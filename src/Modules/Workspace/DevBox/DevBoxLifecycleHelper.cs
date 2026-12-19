using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal static class DevBoxLifecycleHelper
{
    public static DevBoxPlacement ResolvePlacementForEnsure(
        DevBoxNeuronState state, DevBoxPlacement? resolvedInitial, DevBoxSpec? spec)
    {
        var requestedRoot = string.IsNullOrWhiteSpace(spec?.WorkspaceRoot) ? null : spec.WorkspaceRoot.Trim();
        var placement = resolvedInitial
            ?? ((string.IsNullOrWhiteSpace(state.Placement.WorkspaceRoot)
                 || state.Lifecycle is DevBoxLifecycleState.Uninitialized or DevBoxLifecycleState.Error) && requestedRoot is not null
                ? state.Placement with { WorkspaceRoot = requestedRoot }
                : state.Placement);

        if (requestedRoot is not null && string.IsNullOrWhiteSpace(placement.WorkspaceRoot))
        {
            placement = placement with { WorkspaceRoot = requestedRoot };
        }
        return placement;
    }

    public static (DevBoxNeuronState State, DevBoxReadyChanged Signal) BuildOfflineTransition(
        DevBoxNeuronState state, DevBoxPlacement placement, string key, DateTimeOffset now)
    {
        var offline = state with
        {
            Placement = placement,
            Lifecycle = DevBoxLifecycleState.Offline,
            UpdatedAt = now,
            Detail = $"Sticky placement {placement.Kind} is currently unreachable.",
        };
        return (offline, BuildReadySignal(offline, key, now));
    }

    public static (DevBoxNeuronState State, DevBoxReadyChanged Signal) BuildErrorTransition(
        DevBoxNeuronState state, DevBoxPlacement placement, string? error, string key, DateTimeOffset now)
    {
        var errorPlacement = state.Placement.Kind == DevBoxPlacementKind.Unassigned ? placement with { WorkspaceRoot = null } : state.Placement;
        var errored = state with { Placement = errorPlacement, Lifecycle = DevBoxLifecycleState.Error, UpdatedAt = now, Detail = error };
        return (errored, BuildReadySignal(errored, key, now));
    }

    public static (DevBoxNeuronState State, DevBoxReadyChanged Signal) BuildReadyTransition(
        DevBoxNeuronState state, DevBoxPlacement placement, DevBoxAgentResponse resp, DevBoxSpec? spec, string key, DateTimeOffset now)
    {
        var next = state with
        {
            Placement = placement with { WorkspaceRoot = resp.WorkspaceRoot ?? placement.WorkspaceRoot },
            Lifecycle = DevBoxLifecycleState.Ready,
            RepoSlugOrUrl = spec?.RepoSlugOrUrl ?? state.RepoSlugOrUrl,
            ActiveBranch = resp.ActiveBranch ?? spec?.DefaultBranch ?? state.ActiveBranch,
            HeadSha = resp.HeadSha ?? state.HeadSha,
            UpdatedAt = now,
            Detail = null,
        };
        return (next, BuildReadySignal(next, key, now));
    }

    public static DevBoxReadyChanged BuildReadySignal(DevBoxNeuronState s, string key, DateTimeOffset now)
        => new(key, s.Lifecycle, s.Placement.Kind, s.Placement.WorkspaceRoot, s.ActiveBranch, s.HeadSha, now);

    public static void RequireAuthorizedWorkspaceRootCaller(Caller caller, DevBoxSpec? spec)
    {
        if (!string.IsNullOrWhiteSpace(spec?.WorkspaceRoot) && caller.Actor is not (Actor.Person or Actor.Kernel or Actor.Module))
        {
            throw new UnauthorizedAccessException($"Binding a custom WorkspaceRoot requires a Person, Kernel, or Module caller (received {caller.Actor.GetType().Name}).");
        }
    }
}
