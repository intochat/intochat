using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Apps.Approvals;

[JsonConverter(typeof(JsonStringEnumConverter<ApprovalKind>))]
public enum ApprovalKind
{
    FlowStep,
    SynapseStaged,
    StorageWrite,
    Grant,
    Other,
}

public sealed record Approval(
    string PlanId,
    ApprovalKind Kind,
    string Subject,
    string Title,
    string Detail,
    DateTimeOffset Requested,
    DateTimeOffset Expires,
    string TraceId);
