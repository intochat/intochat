using IntoChat.OS.Modules.Plugins;

namespace IntoChat.OS.Modules.Linear;

internal sealed partial class LinearApi
{
    public async Task<LinearIssueState?> CreateIssueAsync(
        string token, string teamKey, string title, string description, string? project,
        string? milestone, string? parentId, int priority, string[]? labels, CancellationToken ct)
    {
        var teamId = await ResolveTeamIdAsync(token, teamKey, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Linear team '{teamKey}' was not found.");
        var (projectId, milestoneId) = await ResolveProjectAndMilestoneAsync(token, project, milestone, ct).ConfigureAwait(false);
        var resolvedParentId = !string.IsNullOrWhiteSpace(parentId) ? (await ReadIssueAsync(token, parentId, ct).ConfigureAwait(false))?.Id ?? parentId : null;
        var labelIds = labels is { Length: > 0 } ? await ResolveLabelIdsAsync(token, labels, ct).ConfigureAwait(false) : null;
        var input = new IssueCreateInput(teamId, title, string.IsNullOrEmpty(description) ? null : description, priority > 0 ? priority : null, projectId, milestoneId, resolvedParentId, labelIds);
        var data = await QueryAsync(token, LinearGraphQlQueries.IssueCreateMutation, new InputVars<IssueCreateInput>(input),
            PluginsCamelJsonContext.Default.GraphQlRequestInputVarsIssueCreateInput, PluginsCamelJsonContext.Default.GraphQlResponseIssueCreateData, ct).ConfigureAwait(false);
        return data.IssueCreate.Issue?.ToDomainState();
    }

    public async Task<LinearIssueState?> UpdateIssueStateAsync(string token, string issueIdOrIdentifier, string statusName, CancellationToken ct)
    {
        var issueData = await QueryAsync(token, LinearGraphQlQueries.IssueByIdQuery, new IdVars(issueIdOrIdentifier),
            PluginsCamelJsonContext.Default.GraphQlRequestIdVars, PluginsCamelJsonContext.Default.GraphQlResponseIssueByIdData, ct).ConfigureAwait(false);
        if (issueData.Issue is not { } issueNode) { return null; }
        var stateId = issueNode.Team?.States?.Nodes?.FirstOrDefault(s => string.Equals(s.Name, statusName, StringComparison.OrdinalIgnoreCase))?.Id
            ?? throw new InvalidOperationException($"Workflow state '{statusName}' was not found for issue '{issueIdOrIdentifier}'.");
        var updated = await QueryAsync(token, LinearGraphQlQueries.IssueUpdateMutation, new IdInputVars<IssueStateUpdateInput>(issueNode.Id, new IssueStateUpdateInput(stateId)),
            PluginsCamelJsonContext.Default.GraphQlRequestIdInputVarsIssueStateUpdateInput, PluginsCamelJsonContext.Default.GraphQlResponseIssueUpdateData, ct).ConfigureAwait(false);
        return updated.IssueUpdate.Issue?.ToDomainState();
    }

    public async Task<LinearIssueState?> UpdateIssueSpecAsync(
        string token, string issueIdOrIdentifier, string? title, string? description, string[]? addBlockedBy, CancellationToken ct)
    {
        var current = await ReadIssueAsync(token, issueIdOrIdentifier, ct).ConfigureAwait(false);
        if (current is null) { return null; }
        var latest = current;
        if (title is not null || description is not null)
        {
            var updated = await QueryAsync(token, LinearGraphQlQueries.IssueUpdateMutation, new IdInputVars<IssueSpecUpdateInput>(current.Id, new IssueSpecUpdateInput(title, description)),
                PluginsCamelJsonContext.Default.GraphQlRequestIdInputVarsIssueSpecUpdateInput, PluginsCamelJsonContext.Default.GraphQlResponseIssueUpdateData, ct).ConfigureAwait(false);
            latest = updated.IssueUpdate.Issue?.ToDomainState() ?? latest;
        }
        if (addBlockedBy is { Length: > 0 })
        {
            await AddBlockRelationsAsync(token, current.Id, addBlockedBy, ct).ConfigureAwait(false);
            latest = await ReadIssueAsync(token, current.Id, ct).ConfigureAwait(false) ?? latest;
        }
        return latest;
    }

    public async Task<LinearIssueState?> AssignIssueAsync(string token, string issueIdOrIdentifier, string? userOrAgent, CancellationToken ct)
    {
        var current = await ReadIssueAsync(token, issueIdOrIdentifier, ct).ConfigureAwait(false);
        if (current is null) { return null; }
        var assigneeId = !string.IsNullOrWhiteSpace(userOrAgent) ? await ResolveUserIdAsync(token, userOrAgent.Trim(), ct).ConfigureAwait(false) : null;
        var updated = await QueryAsync(token, LinearGraphQlQueries.IssueUpdateMutation, new IdInputVars<IssueAssigneeInput>(current.Id, new IssueAssigneeInput(assigneeId)),
            PluginsCamelJsonContext.Default.GraphQlRequestIdInputVarsIssueAssigneeInput, PluginsCamelJsonContext.Default.GraphQlResponseIssueUpdateData, ct).ConfigureAwait(false);
        return updated.IssueUpdate.Issue?.ToDomainState();
    }

    public async Task<LinearCommentEntry?> CreateCommentAsync(string token, string issueIdOrIdentifier, string markdown, CancellationToken ct)
    {
        var issueId = (await ReadIssueAsync(token, issueIdOrIdentifier, ct).ConfigureAwait(false))?.Id ?? issueIdOrIdentifier;
        var data = await QueryAsync(token, LinearGraphQlQueries.CommentCreateMutation, new InputVars<CommentCreateInput>(new CommentCreateInput(issueId, markdown)),
            PluginsCamelJsonContext.Default.GraphQlRequestInputVarsCommentCreateInput, PluginsCamelJsonContext.Default.GraphQlResponseCommentCreateData, ct).ConfigureAwait(false);
        return data.CommentCreate.Comment?.ToEntry(markdown);
    }

    public async Task<LinearMilestoneSummary?> EnsureProjectMilestoneAsync(
        string token, string projectSlugOrId, string name, string description, CancellationToken ct)
    {
        var project = await ReadProjectAsync(token, projectSlugOrId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Linear project '{projectSlugOrId}' was not found.");
        if (project.Milestones.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) is { } existing) { return existing; }
        var data = await QueryAsync(token, LinearGraphQlQueries.ProjectMilestoneCreateMutation,
            new InputVars<MilestoneCreateInput>(new MilestoneCreateInput(project.ProjectId, name, string.IsNullOrEmpty(description) ? null : description)),
            PluginsCamelJsonContext.Default.GraphQlRequestInputVarsMilestoneCreateInput, PluginsCamelJsonContext.Default.GraphQlResponseMilestoneCreateData, ct).ConfigureAwait(false);
        return data.ProjectMilestoneCreate.ProjectMilestone?.ToSummary();
    }

    private async Task<(string? ProjectId, string? MilestoneId)> ResolveProjectAndMilestoneAsync(string token, string? project, string? milestone, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(project) || await ReadProjectAsync(token, project, ct).ConfigureAwait(false) is not { } projectState)
        {
            return (null, null);
        }
        var milestoneId = !string.IsNullOrWhiteSpace(milestone)
            ? projectState.Milestones.FirstOrDefault(m => string.Equals(m.Name, milestone, StringComparison.OrdinalIgnoreCase) || string.Equals(m.Id, milestone, StringComparison.OrdinalIgnoreCase))?.Id
            : null;
        return (projectState.ProjectId, milestoneId);
    }

    private async Task AddBlockRelationsAsync(string token, string issueId, string[] addBlockedBy, CancellationToken ct)
    {
        foreach (var blocker in addBlockedBy.Where(static b => !string.IsNullOrWhiteSpace(b)))
        {
            if (await ReadIssueAsync(token, blocker.Trim(), ct).ConfigureAwait(false) is not { } blockerIssue) { continue; }
            await QueryAsync(token, LinearGraphQlQueries.IssueRelationCreateMutation,
                new InputVars<IssueRelationCreateInput>(new IssueRelationCreateInput(blockerIssue.Id, issueId, "blocks")),
                PluginsCamelJsonContext.Default.GraphQlRequestInputVarsIssueRelationCreateInput, PluginsCamelJsonContext.Default.GraphQlResponseIssueRelationCreateData, ct).ConfigureAwait(false);
        }
    }

    private async Task<string?> ResolveTeamIdAsync(string token, string teamKey, CancellationToken ct)
    {
        var data = await QueryAsync(token, LinearGraphQlQueries.TeamsByKeyQuery, new KeyVars(teamKey),
            PluginsCamelJsonContext.Default.GraphQlRequestKeyVars, PluginsCamelJsonContext.Default.GraphQlResponseTeamsData, ct).ConfigureAwait(false);
        return data.Teams.Nodes?.FirstOrDefault()?.Id;
    }

    private async Task<string[]?> ResolveLabelIdsAsync(string token, string[] labels, CancellationToken ct)
    {
        var wanted = labels.Where(static l => !string.IsNullOrWhiteSpace(l)).Select(static l => l.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0) { return null; }
        var data = await QueryAsync(token, LinearGraphQlQueries.IssueLabelsQuery, PluginsCamelJsonContext.Default.GraphQlResponseLabelsData, ct).ConfigureAwait(false);
        var ids = data.IssueLabels.Nodes?.Where(n => n.Name is not null && wanted.Contains(n.Name) && n.Id is not null).Select(static n => n.Id!).ToArray();
        return ids is { Length: > 0 } ? ids : null;
    }

    private async Task<string?> ResolveUserIdAsync(string token, string userOrAgent, CancellationToken ct)
    {
        var data = await QueryAsync(token, LinearGraphQlQueries.UsersQuery, PluginsCamelJsonContext.Default.GraphQlResponseUsersData, ct).ConfigureAwait(false);
        return data.Users.Nodes?.FirstOrDefault(n =>
            string.Equals(n.Id, userOrAgent, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.Name, userOrAgent, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.DisplayName, userOrAgent, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.Email, userOrAgent, StringComparison.OrdinalIgnoreCase))?.Id;
    }
}
