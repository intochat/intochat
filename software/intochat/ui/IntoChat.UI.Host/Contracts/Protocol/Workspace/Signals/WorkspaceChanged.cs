namespace IntoChat.UI.Protocol.Workspace.Signals;

[Signal("ui.workspace-changed")]
public sealed record WorkspaceChanged(
    string WorkspaceId,
    long Revision) : DigitalBrain.Signal;
