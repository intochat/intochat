using DigitalBrain;

namespace IntoChat.Modules.Flutter.Workspace.Signals;

[Signal("ui.workspace-changed")]
public sealed record WorkspaceChanged(
    string WorkspaceId,
    long Revision) : DigitalBrain.Signal;
