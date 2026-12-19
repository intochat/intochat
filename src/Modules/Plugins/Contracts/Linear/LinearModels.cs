namespace IntoChat.OS.Modules.Linear;

[GenerateSerializer, Alias("linear.milestone-summary")]
public sealed record LinearMilestoneSummary
{
    [Id(0)] public string Id { get; init; } = "";
    [Id(1)] public string Name { get; init; } = "";
    [Id(2)] public string Description { get; init; } = "";
    [Id(3)] public DateTimeOffset? TargetDate { get; init; }
    [Id(4)] public int SortOrder { get; init; }
}

[GenerateSerializer, Alias("linear.issue-summary")]
public sealed record LinearIssueSummary
{
    [Id(0)] public string Id { get; init; } = "";
    [Id(1)] public string Identifier { get; init; } = "";
    [Id(2)] public string Title { get; init; } = "";
    [Id(3)] public string Url { get; init; } = "";
    [Id(4)] public string Status { get; init; } = "Todo";
    [Id(5)] public int Priority { get; init; }
    [Id(6)] public string? Assignee { get; init; }
    [Id(7)] public string? Team { get; init; }
    [Id(8)] public string? Project { get; init; }
    [Id(9)] public string? Milestone { get; init; }
    [Id(10)] public string[] Labels { get; init; } = [];
    [Id(11)] public string[] Blocks { get; init; } = [];
    [Id(12)] public string[] BlockedBy { get; init; } = [];
    [Id(13)] public DateTimeOffset? CreatedAt { get; init; }
    [Id(14)] public DateTimeOffset UpdatedAt { get; init; }
}

[GenerateSerializer, Alias("linear.comment-entry")]
public sealed record LinearCommentEntry
{
    [Id(0)] public string Id { get; init; } = "";
    [Id(1)] public string Author { get; init; } = "";
    [Id(2)] public string Body { get; init; } = "";
    [Id(3)] public string Url { get; init; } = "";
    [Id(4)] public DateTimeOffset CreatedAt { get; init; }
}

[GenerateSerializer, Alias("linear.team-state")]
public sealed record LinearTeamState
{
    [Id(0)] public string TeamId { get; init; } = "";
    [Id(1)] public string Key { get; init; } = "";
    [Id(2)] public string Name { get; init; } = "";
    [Id(3)] public string OrganizationId { get; init; } = "";
    [Id(4)] public string OrganizationName { get; init; } = "";
    [Id(5)] public LinearIssueSummary[] Issues { get; init; } = [];
    [Id(6)] public string[] ProjectSlugs { get; init; } = [];
    [Id(7)] public int NextIssueNumber { get; init; } = 1;
    [Id(8)] public DateTimeOffset? LastSyncedAt { get; init; }
    [Id(9)] public DateTimeOffset? LastWebhookAt { get; init; }
    [Id(10)] public string[] SeenEventKeys { get; init; } = [];
}

[GenerateSerializer, Alias("linear.project-state")]
public sealed record LinearProjectState
{
    [Id(0)] public string ProjectId { get; init; } = "";
    [Id(1)] public string Slug { get; init; } = "";
    [Id(2)] public string Name { get; init; } = "";
    [Id(3)] public string Description { get; init; } = "";
    [Id(4)] public string? TeamKey { get; init; }
    [Id(5)] public string Url { get; init; } = "";
    [Id(6)] public LinearMilestoneSummary[] Milestones { get; init; } = [];
    [Id(7)] public LinearIssueSummary[] Issues { get; init; } = [];
    [Id(8)] public DateTimeOffset? UpdatedAt { get; init; }
    [Id(9)] public string[] SeenEventKeys { get; init; } = [];
}

[GenerateSerializer, Alias("linear.issue-state")]
public sealed record LinearIssueState
{
    [Id(0)] public string Id { get; init; } = "";
    [Id(1)] public string Identifier { get; init; } = "";
    [Id(2)] public string Title { get; init; } = "";
    [Id(3)] public string Description { get; init; } = "";
    [Id(4)] public string Url { get; init; } = "";
    [Id(5)] public string Status { get; init; } = "Todo";
    [Id(6)] public int Priority { get; init; }
    [Id(7)] public string? Assignee { get; init; }
    [Id(8)] public string? Team { get; init; }
    [Id(9)] public string? Project { get; init; }
    [Id(10)] public string? Milestone { get; init; }
    [Id(11)] public string? ParentId { get; init; }
    [Id(12)] public string[] Labels { get; init; } = [];
    [Id(13)] public string[] Blocks { get; init; } = [];
    [Id(14)] public string[] BlockedBy { get; init; } = [];
    [Id(15)] public LinearCommentEntry[] Comments { get; init; } = [];
    [Id(16)] public DateTimeOffset? CreatedAt { get; init; }
    [Id(17)] public DateTimeOffset UpdatedAt { get; init; }
    [Id(18)] public bool Removed { get; init; }
    [Id(19)] public string[] SeenEventKeys { get; init; } = [];

    public LinearIssueSummary ToSummary() => new()
    {
        Id = Id,
        Identifier = Identifier,
        Title = Title,
        Url = Url,
        Status = Status,
        Priority = Priority,
        Assignee = Assignee,
        Team = Team,
        Project = Project,
        Milestone = Milestone,
        Labels = Labels,
        Blocks = Blocks,
        BlockedBy = BlockedBy,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
    };
}

public sealed record LinearWebhookEvent(
    string Delivery,
    string Type,
    string Action,
    string OrganizationId,
    string? IssueId = null,
    string? Identifier = null,
    string? Title = null,
    string? Url = null,
    string? State = null,
    string? Assignee = null,
    string? Team = null,
    string? CommentId = null,
    string? CommentAuthor = null,
    DateTimeOffset? UpdatedAt = null,
    int Priority = 0,
    string[]? Blocks = null,
    string[]? BlockedBy = null,
    string? Description = null,
    string? Project = null,
    string? Milestone = null,
    string[]? Labels = null,
    string? CommentBody = null,
    DateTimeOffset? CreatedAt = null);
