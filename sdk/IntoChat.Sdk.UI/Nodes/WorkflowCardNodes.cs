using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Nodes;

public sealed record ApprovalRowNode(string Label, string OldValue, string NewValue, string? Amount = null, bool Warn = false);

public sealed record ApprovalCard(
    string Key,
    string Id,
    string Title,
    string Summary,
    IReadOnlyList<ApprovalRowNode> Rows,
    string Status = "pending",
    Resolve? Resolve = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Icon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CapabilityLabel = null,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrWhiteSpace(AutomationName) ? AutomationName : !string.IsNullOrWhiteSpace(Title) ? Title : Key ?? "";

    public bool Equals(ApprovalCard? other) =>
        other is not null
        && Id == other.Id
        && Title == other.Title
        && Summary == other.Summary
        && Status == other.Status
        && Icon == other.Icon
        && CapabilityLabel == other.CapabilityLabel
        && Key == other.Key
        && AutomationName == other.AutomationName
        && Equals(Resolve, other.Resolve)
        && Rows.SequenceEqual(other.Rows);

    public override int GetHashCode() => HashCode.Combine(Id, Title, Status, Rows.Count);
}
