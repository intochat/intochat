using IntoChat.Sdk.UI.Host.Protocol.Workspace;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Workspace;

[GenerateSerializer, Alias("ui.workspace-storage")]
internal sealed record WorkspaceStorage
{
    [Id(0)] public long Revision { get; init; }
    [Id(1)] public string[] Operations { get; init; } = [];
    [Id(2)] public string[] Path { get; init; } = [];
    [Id(3)] public string[] Open { get; init; } = [];
    [Id(4)] public WorkspaceViewRef[] OpenViews { get; init; } = [];
    [Id(5)] public string? FocusedViewId { get; init; }
    [Id(6)] public WorkspaceViewRef[] Pins { get; init; } = [];
    [Id(7)] public WorkspaceReceipt[] Receipts { get; init; } = [];
    [Id(8)] public WorkspaceWindow[] Windows { get; init; } = [];
    [Id(9)] public WorkspaceViewRef[] Favourites { get; init; } = [];

    public WorkspaceStorage Advanced(string operationId) => this with
    {
        Revision = checked(Revision + 1),
        Operations = [.. Operations.TakeLast(63), operationId],
    };
}

[GenerateSerializer, Alias("ui.workspace-receipt")]
internal sealed record WorkspaceReceipt([property: Id(0)] string Id, [property: Id(1)] string Digest);
