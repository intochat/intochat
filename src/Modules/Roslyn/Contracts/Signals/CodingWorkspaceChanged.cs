using DigitalBrain;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

[Signal("coding.workspace-changed")]
public sealed record CodingWorkspaceChanged(
    string Key,
    long Generation,
    WorkspacePhase Phase) : DigitalBrain.Signal;
