using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Linear;

/// <summary>Internal cross-aggregate synchronization contract for <c>linear.team</c> twins (not an AI tool surface).</summary>
[Internal, DefaultNeuronType("linear.team")]
public interface ILinearTeamSync
{
    Task RecordIssueSummary(
        LinearIssueSummary summary,
        string? organizationId = null,
        string? organizationName = null,
        DateTimeOffset? syncedAt = null,
        DateTimeOffset? webhookAt = null,
        CancellationToken ct = default);

    Task RemoveIssueSummary(
        string issueId,
        string? identifier = null,
        DateTimeOffset? webhookAt = null,
        CancellationToken ct = default);

    Task RecordSyncMetadata(
        string? organizationId = null,
        string? organizationName = null,
        DateTimeOffset? syncedAt = null,
        DateTimeOffset? webhookAt = null,
        CancellationToken ct = default);
}

/// <summary>Internal cross-aggregate synchronization contract for <c>linear.project</c> twins (not an AI tool surface).</summary>
[Internal, DefaultNeuronType("linear.project")]
public interface ILinearProjectSync
{
    Task UpsertIssue(LinearIssueSummary summary, CancellationToken ct = default);

    Task RemoveIssue(string issueId, string? identifier = null, CancellationToken ct = default);

    Task SyncProject(LinearProjectState snapshot, CancellationToken ct = default);
}

/// <summary>Internal cross-aggregate synchronization contract for <c>linear.issue</c> twins (not an AI tool surface).</summary>
[Internal, DefaultNeuronType("linear.issue")]
public interface ILinearIssueSync
{
    Task SeedFromTeam(LinearIssueState state, string dedupeKey, string? organizationId = null, CancellationToken ct = default);

    Task ApplyWebhookEvent(LinearWebhookEvent receipt, string organizationId, CancellationToken ct = default);

    Task ApplySyncedIssue(LinearIssueState snapshot, string organizationId, bool isNew, bool emitSignal, CancellationToken ct = default);

    Task ApplySyncedComment(LinearCommentEntry comment, string organizationId, bool emitSignal, CancellationToken ct = default);
}
