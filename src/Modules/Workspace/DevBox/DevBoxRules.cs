using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed record DevBoxPlacementStickyRule(DevBoxPlacement Current, DevBoxSpec? Requested) : Rule("devbox.placement.sticky")
{
    public override bool Broken
    {
        get
        {
            if (Requested is null || Current.Kind == DevBoxPlacementKind.None) { return false; }
            if (Requested.PlacementKind != DevBoxPlacementKind.None && Requested.PlacementKind != Current.Kind) { return true; }
            if (!string.IsNullOrWhiteSpace(Requested.Repo) && !string.Equals(Requested.Repo, Current.Repo, StringComparison.Ordinal)) { return true; }
            return Requested.PlacementKind == DevBoxPlacementKind.LocalDirect
                && !string.IsNullOrWhiteSpace(Requested.WorkspaceRoot)
                && !string.Equals(Path.GetFullPath(Requested.WorkspaceRoot), Path.GetFullPath(Current.WorkspaceRoot ?? string.Empty), StringComparison.Ordinal);
        }
    }

    public override string Message => "DevBox placement is immutable after provisioning; destroy and recreate to move placements.";
}

internal sealed record DevBoxReadyRule(DevBoxPlacement Placement, DevBoxLifecycleState Lifecycle) : Rule("devbox.lifecycle.ready")
{
    public override bool Broken => Placement.Kind == DevBoxPlacementKind.None || Lifecycle is DevBoxLifecycleState.Destroyed;
    public override string Message => "DevBox is not provisioned; call Ensure before running code operations.";
}

internal sealed record DevBoxExpectedShaRule(string ExpectedSha, string ActualSha) : Rule("devbox.git.expected-sha")
{
    public override bool Broken => !string.IsNullOrWhiteSpace(ExpectedSha) && !string.Equals(ExpectedSha, ActualSha, StringComparison.OrdinalIgnoreCase);
    public override string Message => $"Stale HEAD SHA: expected {ExpectedSha}, actual {ActualSha}.";
}
