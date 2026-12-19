using System.Globalization;
using DigitalBrain;
using IntoChat.OS.Modules.Linear.Signals;

namespace IntoChat.OS.Modules.Linear;

internal static class LinearIssueSignalMapper
{
    public static bool HasProcessedOutboundEcho(string[] seenEventKeys, string issueId, DateTimeOffset? remoteStamp)
        => remoteStamp is { } stamp
            && (LinearTwinSupport.HasSeen(seenEventKeys, IssueDedupeKey("create", issueId, stamp))
                || LinearTwinSupport.HasSeen(seenEventKeys, IssueDedupeKey("transition", issueId, stamp))
                || LinearTwinSupport.HasSeen(seenEventKeys, IssueDedupeKey("update", issueId, stamp)));

    public static LinearIssueState ApplyWebhookFields(LinearIssueState current, LinearWebhookEvent receipt, string issueId, DateTimeOffset stamp, string eventKey)
        => current with
        {
            Id = issueId,
            Identifier = !string.IsNullOrWhiteSpace(receipt.Identifier) ? LinearKeys.NormalizeIssueKey(receipt.Identifier!) : current.Identifier,
            Title = receipt.Title ?? current.Title,
            Description = receipt.Description ?? current.Description,
            Url = receipt.Url ?? current.Url,
            Status = !string.IsNullOrWhiteSpace(receipt.State) ? receipt.State! : current.Status,
            Priority = receipt.Priority != 0 ? receipt.Priority : current.Priority,
            Assignee = receipt.Assignee ?? current.Assignee,
            Team = !string.IsNullOrWhiteSpace(receipt.Team) ? LinearKeys.NormalizeTeamKey(receipt.Team!) : current.Team,
            Project = receipt.Project ?? current.Project,
            Milestone = receipt.Milestone ?? current.Milestone,
            Labels = receipt.Labels ?? current.Labels,
            Blocks = receipt.Blocks ?? current.Blocks,
            BlockedBy = receipt.BlockedBy ?? current.BlockedBy,
            CreatedAt = receipt.CreatedAt ?? current.CreatedAt,
            UpdatedAt = stamp,
            Removed = false,
            SeenEventKeys = LinearTwinSupport.RecordEventKey(current.SeenEventKeys, eventKey),
        };

    public static Signal[] BuildIssueChangeSignals(LinearIssueState next, string organizationId, bool isNew, string previousStatus, bool hadPrior)
    {
        var subject = LinearTwinSupport.SubjectOf(organizationId, next.Id);
        var version = VersionOf(next.UpdatedAt);
        if (isNew)
        {
            return [new LinearIssueCreated(next.Id, next.Identifier, next.Title, next.Url, next.Status, next.Priority,
                next.Assignee, next.Team, next.Project, next.Milestone, next.Labels, next.Blocks, next.BlockedBy, subject, version)];
        }
        if (hadPrior && !string.Equals(previousStatus, next.Status, StringComparison.OrdinalIgnoreCase))
        {
            return [new LinearIssueTransitioned(next.Id, next.Identifier, previousStatus, next.Status, next.Title, next.Url,
                next.Assignee, next.Team, next.Project, next.Milestone, subject, version)];
        }
        return [BuildUpdatedSignal(next, organizationId)];
    }

    public static LinearIssueTransitioned BuildTransitionSignal(string previousStatus, LinearIssueState next)
        => new(next.Id, next.Identifier, previousStatus, next.Status, next.Title, next.Url,
            next.Assignee, next.Team, next.Project, next.Milestone, LinearTwinSupport.SubjectOf(null, next.Id), VersionOf(next.UpdatedAt));

    public static LinearIssueUpdated BuildUpdatedSignal(LinearIssueState next, string? organizationId, bool removed = false)
        => new(next.Id, next.Identifier, next.Title, next.Url, next.Status, next.Priority, next.Assignee, next.Team, next.Project, next.Milestone,
            next.Labels, next.Blocks, next.BlockedBy, removed, LinearTwinSupport.SubjectOf(organizationId, next.Id), VersionOf(next.UpdatedAt));

    public static LinearIssueState MergeRemote(LinearIssueState current, LinearIssueState? remote, DateTimeOffset now)
        => remote is null ? current with { UpdatedAt = now } : current with
        {
            Id = string.IsNullOrWhiteSpace(remote.Id) ? current.Id : remote.Id,
            Identifier = string.IsNullOrWhiteSpace(remote.Identifier) ? current.Identifier : LinearKeys.NormalizeIssueKey(remote.Identifier),
            Title = string.IsNullOrWhiteSpace(remote.Title) ? current.Title : remote.Title,
            Description = string.IsNullOrEmpty(remote.Description) ? current.Description : remote.Description,
            Url = string.IsNullOrWhiteSpace(remote.Url) ? current.Url : remote.Url,
            Status = string.IsNullOrWhiteSpace(remote.Status) ? current.Status : remote.Status,
            Priority = remote.Priority != 0 ? remote.Priority : current.Priority,
            Assignee = remote.Assignee ?? current.Assignee,
            Team = remote.Team ?? current.Team,
            Project = remote.Project ?? current.Project,
            Milestone = remote.Milestone ?? current.Milestone,
            ParentId = remote.ParentId ?? current.ParentId,
            Labels = remote.Labels.Length > 0 ? remote.Labels : current.Labels,
            Blocks = remote.Blocks.Length > 0 ? remote.Blocks : current.Blocks,
            BlockedBy = remote.BlockedBy.Length > 0 ? remote.BlockedBy : current.BlockedBy,
            CreatedAt = remote.CreatedAt ?? current.CreatedAt,
            UpdatedAt = remote.UpdatedAt > DateTimeOffset.MinValue ? remote.UpdatedAt : now,
        };

    public static string IssueDedupeKey(string action, string issueId, DateTimeOffset updatedAt)
        => $"issue:{action.ToLowerInvariant()}:{issueId}:{updatedAt.ToUnixTimeMilliseconds()}";

    public static string CommentDedupeKey(string commentId) => $"comment:{commentId}";

    private static string VersionOf(DateTimeOffset updatedAt) => updatedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
}
