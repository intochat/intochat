namespace IntoChat.Software.UI.Contracts;

[Signal("ui.workspace-changed")]
public sealed record WorkspaceChanged(
    string WorkspaceId,
    long Revision) : DigitalBrain.Signal;
