namespace IntoChat.Modules.Flutter.Workspace;

public sealed record WorkspaceWindow(string Id, WorkspaceViewRef[] Tabs,
    string ActiveTabId);
