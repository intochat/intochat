namespace IntoChat.Sdk.UI.Host.Protocol.Workspace;

[GenerateSerializer]
public sealed record WorkspaceWindow([property: Id(0)] string Id, [property: Id(1)] WorkspaceViewRef[] Tabs,
    [property: Id(2)] string ActiveTabId);
