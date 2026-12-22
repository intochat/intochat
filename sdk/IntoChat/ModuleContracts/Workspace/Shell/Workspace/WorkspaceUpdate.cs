using System.Text.Json.Serialization;

namespace IntoChat.Modules.Flutter.Workspace;

public sealed record WorkspaceViewRef(string Id, string App,
    string Variant, string Context);

public sealed record WorkspaceUpdate(WorkspaceViewRef[] OpenViews,
    string? FocusedViewId, WorkspaceViewRef[] Pins)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorkspaceWindow[]? Windows { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorkspaceViewRef[]? Favourites { get; init; }
}
