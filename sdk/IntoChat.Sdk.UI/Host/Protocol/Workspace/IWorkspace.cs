using Orleans.Concurrency;
using Orleans;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.UI.Host.Protocol.Workspace;

[NeuronAlias("ui.workspace"), DefaultNeuronType("ui.workspace"), DefaultNeuronKey(DefaultKey)]
public interface IWorkspace : IGrainWithStringKey
{
    const string Type = "ui.workspace";
    const string DefaultKey = "main";

    static string Key(string brainId) => $"{brainId}/main";

    Task<WorkspaceState> Apply(WorkspaceUpdate next, string operationId, long expectedRevision);
    Task<WorkspaceState> Show(string app, string operationId, long expectedRevision);
    Task<WorkspaceState> Back(string operationId, long expectedRevision);
    Task<WorkspaceState> Home(string operationId, long expectedRevision);
    Task<WorkspaceState> Close(string app, string operationId, long expectedRevision);
    Task<WorkspaceState> OpenWindow(string appId) => throw new NotSupportedException();
    Task<WorkspaceState> FocusWindow(string windowId) => throw new NotSupportedException();
    Task<WorkspaceState> CloseWindow(string target) => throw new NotSupportedException();
    Task<WorkspaceState> SelectTab(string windowId, int tabIndex) => throw new NotSupportedException();
    Task<WorkspaceState> NewTab(string? windowId = null, string appId = "ino") => throw new NotSupportedException();
    Task<WorkspaceState> SetPinned(string appId, bool pinned) => throw new NotSupportedException();
    Task<WorkspaceState> ToggleFavourite(string windowId) => throw new NotSupportedException();
    [ReadOnly] Task<WorkspaceState> Read();
}
