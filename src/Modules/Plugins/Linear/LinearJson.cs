using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Linear;

internal sealed record GraphQlRequest<TVariables>(
    string Query,
    TVariables? Variables = default);

internal sealed record GraphQlResponse<TData>(
    TData? Data,
    GraphQlError[]? Errors);

internal sealed record GraphQlError(
    string? Message,
    GraphQlErrorExtensions? Extensions);

internal sealed record GraphQlErrorExtensions(string? Code);

internal sealed record LinearNodes<T>(T[]? Nodes, LinearPageInfo? PageInfo = null);
internal sealed record LinearPageInfo(bool HasNextPage, string? EndCursor);

internal sealed record LinearNamedNode(string? Id, string? Name);
internal sealed record LinearUserNode(string? Id, string? Name, string? DisplayName, string? Email)
{
    public string BestName => DisplayName ?? Name ?? "";
}

internal sealed record LinearOrgNode(string Id, string? Name, string? UrlKey);
internal sealed record LinearProjectRefNode(string? Id, string? SlugId, string? Name);
internal sealed record LinearIssueIdNode(string? Id, string? Identifier);

internal sealed record LinearRelationNode(
    string? Type,
    LinearIssueIdNode? RelatedIssue,
    LinearIssueIdNode? Issue);

internal sealed record LinearCommentNode(
    string? Id,
    string? Body,
    string? Url,
    DateTimeOffset? CreatedAt,
    LinearUserNode? User,
    LinearIssueIdNode? Issue)
{
    public LinearCommentEntry ToEntry(string? fallbackBody = null) => new()
    {
        Id = Id ?? "",
        Author = User?.BestName ?? "",
        Body = Body ?? fallbackBody ?? "",
        Url = Url ?? "",
        CreatedAt = CreatedAt ?? DateTimeOffset.MinValue,
    };
}

internal sealed record LinearMilestoneNode(
    string? Id,
    string? Name,
    string? Description,
    DateTimeOffset? TargetDate,
    double SortOrder)
{
    public LinearMilestoneSummary ToSummary() => new()
    {
        Id = Id ?? "",
        Name = Name ?? "",
        Description = Description ?? "",
        TargetDate = TargetDate,
        SortOrder = (int)SortOrder,
    };
}

internal sealed record LinearTeamNode(
    string? Id,
    string? Key,
    string? Name,
    LinearOrgNode? Organization,
    LinearNodes<LinearNamedNode>? States,
    LinearNodes<LinearProjectRefNode>? Projects,
    LinearNodes<LinearIssueNode>? Issues);

internal sealed record LinearProjectNode(
    string? Id,
    string? SlugId,
    string? Name,
    string? Description,
    string? Url,
    DateTimeOffset? UpdatedAt,
    LinearNodes<LinearTeamNode>? Teams,
    LinearNodes<LinearMilestoneNode>? ProjectMilestones,
    LinearNodes<LinearIssueNode>? Issues);

internal sealed record LinearIssueNode(
    string Id,
    string? Identifier,
    string? Title,
    string? Description,
    string? Url,
    double Priority,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt,
    LinearNamedNode? State,
    LinearUserNode? Assignee,
    LinearTeamNode? Team,
    LinearProjectRefNode? Project,
    LinearNamedNode? ProjectMilestone,
    LinearIssueIdNode? Parent,
    LinearNodes<LinearNamedNode>? Labels,
    LinearNodes<LinearRelationNode>? Relations,
    LinearNodes<LinearRelationNode>? InverseRelations,
    LinearNodes<LinearCommentNode>? Comments)
{
    public LinearIssueState ToDomainState() => new()
    {
        Id = Id,
        Identifier = Identifier ?? "",
        Title = Title ?? "",
        Description = Description ?? "",
        Url = Url ?? "",
        Status = State?.Name ?? "",
        Priority = (int)Priority,
        Assignee = Assignee is null ? null : (Assignee.DisplayName ?? Assignee.Name),
        Team = Team?.Key,
        Project = Project is null ? null : (Project.SlugId ?? Project.Name),
        Milestone = ProjectMilestone?.Name,
        ParentId = Parent?.Identifier,
        Labels = Labels?.Nodes is { Length: > 0 } lbls
            ? [.. lbls.Select(static l => l.Name).Where(static n => !string.IsNullOrWhiteSpace(n)).Select(static n => n!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)]
            : [],
        Blocks = ExtractBlockTargets(Relations?.Nodes, related: true),
        BlockedBy = ExtractBlockTargets(InverseRelations?.Nodes, related: false),
        Comments = Comments?.Nodes is { Length: > 0 } cmts ? [.. cmts.Select(static c => c.ToEntry())] : [],
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt ?? DateTimeOffset.MinValue,
    };

    private static string[] ExtractBlockTargets(LinearRelationNode[]? nodes, bool related)
    {
        if (nodes is not { Length: > 0 })
        {
            return [];
        }

        return [.. nodes
            .Where(static r => string.Equals(r.Type, "blocks", StringComparison.OrdinalIgnoreCase))
            .Select(r => (related ? r.RelatedIssue : r.Issue)?.Identifier)
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Select(static id => id!.Trim())
            .Distinct(StringComparer.Ordinal)];
    }
}

// Query response shapes
internal sealed record IdentityData(LinearUserNode Viewer, LinearOrgNode Organization);
internal sealed record IssuesData(LinearNodes<LinearIssueNode> Issues);
internal sealed record CommentsData(LinearNodes<LinearCommentNode> Comments);
internal sealed record TeamsData(LinearNodes<LinearTeamNode> Teams);
internal sealed record IssueByIdData(LinearIssueNode? Issue);
internal sealed record ProjectsData(LinearNodes<LinearProjectNode> Projects);
internal sealed record LabelsData(LinearNodes<LinearNamedNode> IssueLabels);
internal sealed record UsersData(LinearNodes<LinearUserNode> Users);
internal sealed record IssueMutationPayload(bool Success, LinearIssueNode? Issue);
internal sealed record IssueCreateData(IssueMutationPayload IssueCreate);
internal sealed record IssueUpdateData(IssueMutationPayload IssueUpdate);
internal sealed record RelationPayload(bool Success);
internal sealed record IssueRelationCreateData(RelationPayload IssueRelationCreate);
internal sealed record CommentPayload(bool Success, LinearCommentNode? Comment);
internal sealed record CommentCreateData(CommentPayload CommentCreate);
internal sealed record MilestonePayload(bool Success, LinearMilestoneNode? ProjectMilestone);
internal sealed record MilestoneCreateData(MilestonePayload ProjectMilestoneCreate);
internal sealed record WebhookNode(string? Id);
internal sealed record WebhookPayload(bool Success, WebhookNode? Webhook);
internal sealed record WebhookCreateData(WebhookPayload WebhookCreate);
internal sealed record WebhookUpdateData(WebhookPayload WebhookUpdate);
internal sealed record WebhookDeleteData(WebhookPayload WebhookDelete);

// Variable shapes
internal sealed record EmptyVars;
internal sealed record SinceAfterVars(string Since, string? After = null);
internal sealed record KeyVars(string Key);
internal sealed record IdVars(string Id);
internal sealed record InputVars<TInput>(TInput Input);
internal sealed record IdInputVars<TInput>(string Id, TInput Input);

internal sealed record IssueCreateInput(
    string TeamId,
    string Title,
    string? Description = null,
    int? Priority = null,
    string? ProjectId = null,
    string? ProjectMilestoneId = null,
    string? ParentId = null,
    string[]? LabelIds = null);

internal sealed record IssueStateUpdateInput(string StateId);
internal sealed record IssueSpecUpdateInput(string? Title = null, string? Description = null);
internal sealed record IssueAssigneeInput(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? AssigneeId);
internal sealed record IssueRelationCreateInput(string IssueId, string RelatedIssueId, string Type);
internal sealed record CommentCreateInput(string IssueId, string Body);
internal sealed record MilestoneCreateInput(string ProjectId, string Name, string? Description = null);
internal sealed record WebhookCreateInput(string Url, string Secret, string Label, bool AllPublicTeams, string[] ResourceTypes);
internal sealed record WebhookUpdateInput(string Url, string Secret);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GraphQlRequest<EmptyVars>))]
[JsonSerializable(typeof(GraphQlRequest<SinceAfterVars>))]
[JsonSerializable(typeof(GraphQlRequest<KeyVars>))]
[JsonSerializable(typeof(GraphQlRequest<IdVars>))]
[JsonSerializable(typeof(GraphQlRequest<InputVars<IssueCreateInput>>))]
[JsonSerializable(typeof(GraphQlRequest<IdInputVars<IssueStateUpdateInput>>))]
[JsonSerializable(typeof(GraphQlRequest<IdInputVars<IssueSpecUpdateInput>>))]
[JsonSerializable(typeof(GraphQlRequest<IdInputVars<IssueAssigneeInput>>))]
[JsonSerializable(typeof(GraphQlRequest<InputVars<IssueRelationCreateInput>>))]
[JsonSerializable(typeof(GraphQlRequest<InputVars<CommentCreateInput>>))]
[JsonSerializable(typeof(GraphQlRequest<InputVars<MilestoneCreateInput>>))]
[JsonSerializable(typeof(GraphQlRequest<InputVars<WebhookCreateInput>>))]
[JsonSerializable(typeof(GraphQlRequest<IdInputVars<WebhookUpdateInput>>))]
[JsonSerializable(typeof(GraphQlResponse<IdentityData>))]
[JsonSerializable(typeof(GraphQlResponse<IssuesData>))]
[JsonSerializable(typeof(GraphQlResponse<CommentsData>))]
[JsonSerializable(typeof(GraphQlResponse<TeamsData>))]
[JsonSerializable(typeof(GraphQlResponse<IssueByIdData>))]
[JsonSerializable(typeof(GraphQlResponse<ProjectsData>))]
[JsonSerializable(typeof(GraphQlResponse<LabelsData>))]
[JsonSerializable(typeof(GraphQlResponse<UsersData>))]
[JsonSerializable(typeof(GraphQlResponse<IssueCreateData>))]
[JsonSerializable(typeof(GraphQlResponse<IssueUpdateData>))]
[JsonSerializable(typeof(GraphQlResponse<IssueRelationCreateData>))]
[JsonSerializable(typeof(GraphQlResponse<CommentCreateData>))]
[JsonSerializable(typeof(GraphQlResponse<MilestoneCreateData>))]
[JsonSerializable(typeof(GraphQlResponse<WebhookCreateData>))]
[JsonSerializable(typeof(GraphQlResponse<WebhookUpdateData>))]
[JsonSerializable(typeof(GraphQlResponse<WebhookDeleteData>))]
[JsonSerializable(typeof(LinearTwinOp))]
[JsonSerializable(typeof(LinearTwinResult))]
internal sealed partial class LinearJson : JsonSerializerContext;
