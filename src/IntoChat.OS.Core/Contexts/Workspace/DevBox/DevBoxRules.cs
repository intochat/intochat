using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed record DevBoxPlacementStickyRule(DevBoxPlacement Current, DevBoxSpec? Requested) : Rule("devbox.placement.sticky")
{
    public override bool Broken
    {
        get
        {
            if (Current.Kind == DevBoxPlacementKind.Unassigned || Requested is null)
            {
                return false;
            }

            if (Requested.PreferredPlacement is { } requestedKind && requestedKind != Current.Kind)
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(Requested.PreferredMachineId)
                && Current.Kind == DevBoxPlacementKind.PairedPc
                && !string.Equals(Requested.PreferredMachineId.Trim(), Current.MachineId, StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(Requested.ContainerEndpoint)
                && Current.Kind == DevBoxPlacementKind.CloudContainer
                && !string.Equals(Requested.ContainerEndpoint.Trim().TrimEnd('/'), Current.Endpoint?.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }
    }

    public override string Message
        => $"DevBox placement is sticky at {Current.Kind} and cannot change mid-session.";
}

internal sealed record DevBoxReadyRule(DevBoxPlacement Placement, DevBoxLifecycleState Lifecycle) : Rule("devbox.lifecycle.ready")
{
    public override bool Broken
        => Placement.Kind == DevBoxPlacementKind.Unassigned || Lifecycle is DevBoxLifecycleState.Uninitialized or DevBoxLifecycleState.Hibernated or DevBoxLifecycleState.Offline;

    public override string Message
        => $"DevBox is not ready (placement={Placement.Kind}, lifecycle={Lifecycle}). Call EnsureReady first.";
}

internal sealed record DevBoxExpectedShaRule(string ExpectedSha, string ActualSha) : Rule("devbox.git.expected-sha")
{
    public override bool Broken
        => !string.Equals(ExpectedSha.Trim(), ActualSha.Trim(), StringComparison.OrdinalIgnoreCase);

    public override string Message
        => $"Expected commit SHA '{ExpectedSha}' does not match current HEAD '{ActualSha}'.";
}
