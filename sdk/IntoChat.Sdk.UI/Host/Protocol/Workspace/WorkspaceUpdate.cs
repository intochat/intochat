using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Host.Protocol.Workspace;

[GenerateSerializer]
public sealed record WorkspaceViewRef([property: Id(0)] string Id, [property: Id(1)] string App,
    [property: Id(2)] string Variant, [property: Id(3)] string Context);

[GenerateSerializer]
public sealed record WorkspaceUpdate([property: Id(0)] WorkspaceViewRef[] OpenViews,
    [property: Id(1)] string? FocusedViewId, [property: Id(2)] WorkspaceViewRef[] Pins)
{
    [Id(3), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorkspaceWindow[]? Windows { get; init; }
    [Id(4), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorkspaceViewRef[]? Favourites { get; init; }
}
