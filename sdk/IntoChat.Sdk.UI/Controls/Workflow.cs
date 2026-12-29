using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Sdk.UI.Controls;

public sealed record Resolve(string PlanId);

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
    string AutomationName = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnApprove = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnReject = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ApproveLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RejectLabel = null) : Node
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
        && Equals(OnApprove, other.OnApprove)
        && Equals(OnReject, other.OnReject)
        && ApproveLabel == other.ApproveLabel
        && RejectLabel == other.RejectLabel
        && Rows.SequenceEqual(other.Rows);

    public override int GetHashCode() => HashCode.Combine(Id, Title, Status, Rows.Count, OnApprove, OnReject);
}

public sealed record TaskProgressStep(string Label, string Status);

public sealed record TaskProgressCard(
    string Key,
    string Title,
    IReadOnlyList<TaskProgressStep> Steps,
    bool Collapsible = true) : Node
{
    public bool Equals(TaskProgressCard? other) =>
        other is not null
        && Key == other.Key
        && Title == other.Title
        && Collapsible == other.Collapsible
        && SequenceHash.Equal(Steps, other.Steps);

    public override int GetHashCode() => HashCode.Combine(Key, Title, Collapsible, SequenceHash.Of(Steps));
}


public sealed record TurnActivityStep(
    string Label,
    string Status,
    string? ArgumentsJson = null,
    string? OutputPreview = null);

public sealed record TurnActivity(
    string Key,
    string? ThinkingText = null,
    int? ThinkingDurationMs = null,
    IReadOnlyList<TurnActivityStep>? Steps = null,
    bool IsStreaming = false) : Node;
