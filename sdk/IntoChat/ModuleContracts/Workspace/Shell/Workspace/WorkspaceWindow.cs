namespace IntoChat.UI.Protocol.Workspace;

public sealed record WorkspaceWindow(string Id, WorkspaceViewRef[] Tabs,
    string ActiveTabId);
