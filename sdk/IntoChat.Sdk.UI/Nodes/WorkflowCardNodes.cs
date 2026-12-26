using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Nodes;

public sealed record ApprovalRowNode(string Label, string OldValue, string NewValue, string? Amount = null, bool Warn = false);

public sealed record ApprovalCardNode(
    string Key,
    string Id,
    string Title,
    string Summary,
    IReadOnlyList<ApprovalRowNode> Rows,
    string ValueLabel = "Value",
    string SystemName = "DigitalBrain",
    string Status = "pending",
    Resolve? Resolve = null,
    string? SourceNeuronUri = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Icon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CapabilityLabel = null,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrWhiteSpace(AutomationName) ? AutomationName : !string.IsNullOrWhiteSpace(Title) ? Title : Key ?? "";

    public bool Equals(ApprovalCardNode? other) =>
        other is not null &&
        Id == other.Id &&
        Title == other.Title &&
        Summary == other.Summary &&
        ValueLabel == other.ValueLabel &&
        SystemName == other.SystemName &&
        Status == other.Status &&
        SourceNeuronUri == other.SourceNeuronUri &&
        Icon == other.Icon &&
        CapabilityLabel == other.CapabilityLabel &&
        Key == other.Key &&
        AutomationName == other.AutomationName &&
        Equals(Resolve, other.Resolve) &&
        Rows.SequenceEqual(other.Rows);

    public override int GetHashCode() => HashCode.Combine(Id, Title, Status, Rows.Count);
}
