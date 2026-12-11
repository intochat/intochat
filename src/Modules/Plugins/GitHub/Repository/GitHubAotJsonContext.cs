using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal sealed record PullRequestRevisionPayload(
    [property: JsonPropertyName("RepositoryId")] long RepositoryId,
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("head")] string Head,
    [property: JsonPropertyName("base")] string Base,
    [property: JsonPropertyName("merge")] string? Merge,
    [property: JsonPropertyName("state")] string? State,
    [property: JsonPropertyName("draft")] bool Draft);

internal sealed record PullRequestCiRevisionPayload(
    [property: JsonPropertyName("revision")] string Revision,
    [property: JsonPropertyName("ciSha")] string CiSha,
    [property: JsonPropertyName("complete")] bool Complete,
    [property: JsonPropertyName("checks")] IReadOnlyList<GitHubCheck> Checks);

internal sealed record CheckSuiteEvidenceItem(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("state")] string? State,
    [property: JsonPropertyName("conclusion")] string? Conclusion);

internal sealed record CheckEvidencePayload(
    [property: JsonPropertyName("checks")] GitHubCheck[] Checks,
    [property: JsonPropertyName("suites")] CheckSuiteEvidenceItem[] Suites);

internal sealed record CreateIssuePayload(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("body"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Body,
    [property: JsonPropertyName("labels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Labels,
    [property: JsonPropertyName("assignees"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Assignees);

internal sealed record EditIssuePayload(
    [property: JsonPropertyName("title"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title,
    [property: JsonPropertyName("body"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Body,
    [property: JsonPropertyName("state"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? State);

internal sealed record IssueLabelsPayload([property: JsonPropertyName("labels")] string[] Labels);
internal sealed record IssueAssigneesPayload([property: JsonPropertyName("assignees")] string[] Assignees);
internal sealed record ClosePullRequestPayload([property: JsonPropertyName("state")] string State);
internal sealed record CreateCommentPayload([property: JsonPropertyName("body")] string Body);
internal sealed record UpdateGitRefPayload(
    [property: JsonPropertyName("sha")] string Sha,
    [property: JsonPropertyName("force")] bool Force);
internal sealed record CreateGitRefPayload(
    [property: JsonPropertyName("ref")] string Ref,
    [property: JsonPropertyName("sha")] string Sha);
internal sealed record CreatePullRequestPayload(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("head")] string Head,
    [property: JsonPropertyName("base")] string Base,
    [property: JsonPropertyName("body"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Body,
    [property: JsonPropertyName("draft")] bool Draft);
internal sealed record SubmitReviewCommentPayload(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("body")] string Body);
internal sealed record SubmitReviewPayload(
    [property: JsonPropertyName("commit_id")] string CommitId,
    [property: JsonPropertyName("body"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Body,
    [property: JsonPropertyName("event")] string Event,
    [property: JsonPropertyName("comments"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SubmitReviewCommentPayload[]? Comments);
internal sealed record MergePullRequestPayload(
    [property: JsonPropertyName("sha")] string Sha,
    [property: JsonPropertyName("merge_method")] string MergeMethod);
internal sealed record GitHubMergeResultWire(
    [property: JsonPropertyName("sha")] string? Sha,
    [property: JsonPropertyName("merged")] bool Merged,
    [property: JsonPropertyName("message")] string? Message);
internal sealed record GraphQlReadyForReviewVariables([property: JsonPropertyName("id")] string Id);

internal sealed record GraphQlReadyForReviewPayload(
    [property: JsonPropertyName("query")] string Query,
    [property: JsonPropertyName("variables")] GraphQlReadyForReviewVariables Variables);

internal sealed record IssueRevisionPayload(
    [property: JsonPropertyName("RepositoryId")] long RepositoryId,
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("isOpen")] bool IsOpen,
    [property: JsonPropertyName("labels")] string[] Labels,
    [property: JsonPropertyName("assignees")] string[] Assignees,
    [property: JsonPropertyName("commentCount")] int CommentCount,
    [property: JsonPropertyName("updatedAt")] DateTimeOffset? UpdatedAt);

// Inbound GitHub REST wire DTOs
internal sealed record GitHubRepoMetaWire([property: JsonPropertyName("default_branch")] string? DefaultBranch);
internal sealed record GitHubUserWire([property: JsonPropertyName("login")] string? Login);
internal sealed record GitHubTeamWire([property: JsonPropertyName("slug")] string? Slug);
internal sealed record GitHubPrMarkerWire([property: JsonPropertyName("url")] string? Url);
internal sealed record GitHubAppWire([property: JsonPropertyName("id")] long Id);
internal sealed record GitHubSuiteIdWire([property: JsonPropertyName("id")] long Id);
internal sealed record GitHubShaWire([property: JsonPropertyName("sha")] string? Sha);
internal sealed record GitHubGitCommitWire([property: JsonPropertyName("parents")] GitHubShaWire[]? Parents);

internal sealed record GitHubRepoOwnerWire(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("owner")] GitHubUserWire? Owner);

internal sealed record GitHubBranchRefWire(
    [property: JsonPropertyName("ref")] string? Ref,
    [property: JsonPropertyName("sha")] string? Sha,
    [property: JsonPropertyName("repo")] GitHubRepoOwnerWire? Repo);

internal sealed record GitHubIssueWire(
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("body")] string? Body,
    [property: JsonPropertyName("html_url")] string? HtmlUrl,
    [property: JsonPropertyName("repository_url")] string? RepositoryUrl,
    [property: JsonPropertyName("state")] string? State,
    [property: JsonPropertyName("user")] GitHubUserWire? User,
    [property: JsonPropertyName("labels")] JsonElement? Labels,
    [property: JsonPropertyName("assignees")] GitHubUserWire[]? Assignees,
    [property: JsonPropertyName("assignee")] GitHubUserWire? Assignee,
    [property: JsonPropertyName("comments")] int Comments,
    [property: JsonPropertyName("created_at")] DateTimeOffset? CreatedAt,
    [property: JsonPropertyName("updated_at")] DateTimeOffset? UpdatedAt,
    [property: JsonPropertyName("pull_request")] GitHubPrMarkerWire? PullRequest);

internal sealed record GitHubPullWire(
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("node_id")] string? NodeId,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("body")] string? Body,
    [property: JsonPropertyName("html_url")] string? HtmlUrl,
    [property: JsonPropertyName("state")] string? State,
    [property: JsonPropertyName("draft")] bool Draft,
    [property: JsonPropertyName("merged")] bool Merged,
    [property: JsonPropertyName("merge_commit_sha")] string? MergeCommitSha,
    [property: JsonPropertyName("user")] GitHubUserWire? User,
    [property: JsonPropertyName("head")] GitHubBranchRefWire? Head,
    [property: JsonPropertyName("base")] GitHubBranchRefWire? Base,
    [property: JsonPropertyName("requested_reviewers")] GitHubUserWire[]? RequestedReviewers,
    [property: JsonPropertyName("requested_teams")] GitHubTeamWire[]? RequestedTeams,
    [property: JsonPropertyName("created_at")] DateTimeOffset? CreatedAt,
    [property: JsonPropertyName("updated_at")] DateTimeOffset? UpdatedAt);

internal sealed record GitHubCommentWire(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("user")] GitHubUserWire? User,
    [property: JsonPropertyName("body")] string? Body,
    [property: JsonPropertyName("path")] string? Path,
    [property: JsonPropertyName("line")] int? Line,
    [property: JsonPropertyName("html_url")] string? HtmlUrl,
    [property: JsonPropertyName("created_at")] DateTimeOffset? CreatedAt);

internal sealed record GitHubReviewWire(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("user")] GitHubUserWire? User,
    [property: JsonPropertyName("body")] string? Body,
    [property: JsonPropertyName("state")] string? State,
    [property: JsonPropertyName("commit_id")] string? CommitId,
    [property: JsonPropertyName("submitted_at")] DateTimeOffset? SubmittedAt,
    [property: JsonPropertyName("html_url")] string? HtmlUrl);

internal sealed record GitHubPullFileWire(
    [property: JsonPropertyName("filename")] string? Filename,
    [property: JsonPropertyName("previous_filename")] string? PreviousFilename,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("patch")] string? Patch,
    [property: JsonPropertyName("additions")] int Additions,
    [property: JsonPropertyName("deletions")] int Deletions,
    [property: JsonPropertyName("sha")] string? Sha);

internal sealed record GitHubCheckRunWire(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("head_sha")] string? HeadSha,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("conclusion")] string? Conclusion,
    [property: JsonPropertyName("app")] GitHubAppWire? App,
    [property: JsonPropertyName("check_suite")] GitHubSuiteIdWire? CheckSuite,
    [property: JsonPropertyName("started_at")] DateTimeOffset? StartedAt,
    [property: JsonPropertyName("completed_at")] DateTimeOffset? CompletedAt);

internal sealed record GitHubCheckSuiteWire(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("conclusion")] string? Conclusion);

internal sealed record GitHubCommitStatusWire(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("context")] string? Context,
    [property: JsonPropertyName("state")] string? State,
    [property: JsonPropertyName("created_at")] DateTimeOffset? CreatedAt,
    [property: JsonPropertyName("updated_at")] DateTimeOffset? UpdatedAt);

internal sealed record GitHubCheckRunsPageWire(
    [property: JsonPropertyName("total_count")] int TotalCount,
    [property: JsonPropertyName("check_runs")] GitHubCheckRunWire[]? CheckRuns);

internal sealed record GitHubCheckSuitesPageWire(
    [property: JsonPropertyName("total_count")] int TotalCount,
    [property: JsonPropertyName("check_suites")] GitHubCheckSuiteWire[]? CheckSuites);

[JsonSerializable(typeof(PullRequestRevisionPayload))]
[JsonSerializable(typeof(PullRequestCiRevisionPayload))]
[JsonSerializable(typeof(CheckEvidencePayload))]
[JsonSerializable(typeof(CreateIssuePayload))]
[JsonSerializable(typeof(EditIssuePayload))]
[JsonSerializable(typeof(IssueLabelsPayload))]
[JsonSerializable(typeof(IssueAssigneesPayload))]
[JsonSerializable(typeof(ClosePullRequestPayload))]
[JsonSerializable(typeof(CreateCommentPayload))]
[JsonSerializable(typeof(UpdateGitRefPayload))]
[JsonSerializable(typeof(CreateGitRefPayload))]
[JsonSerializable(typeof(CreatePullRequestPayload))]
[JsonSerializable(typeof(SubmitReviewCommentPayload))]
[JsonSerializable(typeof(SubmitReviewPayload))]
[JsonSerializable(typeof(MergePullRequestPayload))]
[JsonSerializable(typeof(GitHubMergeResultWire))]
[JsonSerializable(typeof(GraphQlReadyForReviewPayload))]
[JsonSerializable(typeof(IssueRevisionPayload))]
[JsonSerializable(typeof(GitHubRepoMetaWire))]
[JsonSerializable(typeof(GitHubGitCommitWire))]
[JsonSerializable(typeof(GitHubIssueWire))]
[JsonSerializable(typeof(GitHubIssueWire[]))]
[JsonSerializable(typeof(GitHubPullWire))]
[JsonSerializable(typeof(GitHubPullWire[]))]
[JsonSerializable(typeof(GitHubCommentWire))]
[JsonSerializable(typeof(GitHubCommentWire[]))]
[JsonSerializable(typeof(GitHubReviewWire))]
[JsonSerializable(typeof(GitHubReviewWire[]))]
[JsonSerializable(typeof(GitHubPullFileWire[]))]
[JsonSerializable(typeof(GitHubCommitStatusWire[]))]
[JsonSerializable(typeof(GitHubCheckRunsPageWire))]
[JsonSerializable(typeof(GitHubCheckSuitesPageWire))]
[JsonSerializable(typeof(GitHubTwinOp))]
[JsonSerializable(typeof(GitHubTwinResult))]
[JsonSerializable(typeof(JsonElement))]
internal sealed partial class GitHubAotJsonContext : JsonSerializerContext;
