using DigitalBrain.Contracts;


namespace IntoChat.OS.Modules.Flutter.Workspace;

[NeuronAlias("ui.workspace"), DefaultNeuronType("ui.workspace"), DefaultNeuronKey("main")]
public interface IWorkspace
{
    const string Type = "ui.workspace";
    const string DefaultKey = "main";

    // The brain's one workspace (R4-19 singleton key; clean break from the bare brain key).
    static string Key(string brainId) => $"{brainId}/main";

    Task<WorkspaceState> Apply(WorkspaceUpdate next, string operationId, long expectedRevision);
    Task<WorkspaceState> Show(string app, string operationId, long expectedRevision);
    Task<WorkspaceState> Back(string operationId, long expectedRevision);
    Task<WorkspaceState> Home(string operationId, long expectedRevision);
    Task<WorkspaceState> Close(string app, string operationId, long expectedRevision);
    Task<WorkspaceState> OpenWindow(string appId);
    Task<WorkspaceState> FocusWindow(string windowId);
    Task<WorkspaceState> CloseWindow(string target);
    Task<WorkspaceState> SelectTab(string windowId, int tabIndex);
    Task<WorkspaceState> NewTab(string? windowId = null, string appId = "ino");
    Task<WorkspaceState> SetPinned(string appId, bool pinned);
    Task<WorkspaceState> ToggleFavourite(string windowId);
    [DigitalBrain.Contracts.ReadOnlyCall] Task<WorkspaceState> Read();
}
