using System.Globalization;
using System.Net;
using System.Text.Json;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Plugins;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal sealed class GitHubPullRequestMutationsClient(GitHubHttpClient http, GitHubIssuesClient issuesClient, GitHubPullRequestsClient pullsClient)
{
    public async Task PushBranchAsync(GitHubRepository repository, string branch, string expectedCommitSha, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedCommitSha);
        using var activity = GitHubHttpClient.Activities.StartActivity("github.push_branch");
        activity?.SetTag("github.repository.id", repository.RepositoryId).SetTag("github.branch", branch);

        var branchName = branch.StartsWith("refs/heads/", StringComparison.Ordinal) ? branch["refs/heads/".Length..] : branch;
        GitCommandRunner.ValidateGitPushInputs(branchName, expectedCommitSha);
        var refName = $"heads/{branchName}";
        var bearer = await http.GetWriteBearerAsync(repository, GitHubWriteScope.ContentsWrite, cancellationToken).ConfigureAwait(false);
        var updateJson = JsonSerializer.Serialize(new UpdateGitRefPayload(expectedCommitSha, false), PluginsPascalJsonContext.Default.UpdateGitRefPayload);
        using var updateResponse = await http.SendRawWriteAsync(repository, bearer, HttpMethod.Patch, $"{repository.RepositoryPath}/git/refs/{refName}", updateJson, "GitHub branch reference could not be updated.", cancellationToken).ConfigureAwait(false);
        if (updateResponse.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity)
        {
            var createJson = JsonSerializer.Serialize(new CreateGitRefPayload($"refs/{refName}", expectedCommitSha), PluginsPascalJsonContext.Default.CreateGitRefPayload);
            _ = await http.SendWriteWithBearerAsync(repository, bearer, HttpMethod.Post, $"{repository.RepositoryPath}/git/refs", createJson, "GitHub refused creating the branch reference.", "GitHub branch reference could not be created.", cancellationToken).ConfigureAwait(false);
            return;
        }

        if (updateResponse.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { throw new GitHubAccessDeniedException("GitHub refused pushing the branch reference."); }
        if (!updateResponse.IsSuccessStatusCode) { throw new GitHubUnavailableException("GitHub branch reference could not be updated."); }
    }

    public async Task<GitHubPrState> CreatePullRequestAsync(
        GitHubRepository repository, string title, string head, string baseBranch, string body, bool draft, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(head);
        using var activity = GitHubHttpClient.Activities.StartActivity("github.create_pull_request");
        activity?.SetTag("github.repository.id", repository.RepositoryId).SetTag("github.pull_request.title", title);

        var payloadJson = JsonSerializer.Serialize(new CreatePullRequestPayload(title, head, baseBranch, string.IsNullOrEmpty(body) ? null : body, draft), PluginsPascalJsonContext.Default.CreatePullRequestPayload);
        var responseBody = await http.SendWriteJsonAsync(repository, GitHubWriteScope.PullRequestsWrite, HttpMethod.Post, $"{repository.RepositoryPath}/pulls", payloadJson, "GitHub refused creating the pull request.", "GitHub pull request could not be created.", cancellationToken).ConfigureAwait(false);
        var pr = JsonSerializer.Deserialize(responseBody, PluginsPascalJsonContext.Default.GitHubPullWire) ?? throw GitHubHttpClient.InvalidEvidence();
        return MapCreatedPullRequest(repository, pr, title, head, baseBranch, body);
    }

    private GitHubPrState MapCreatedPullRequest(GitHubRepository repository, GitHubPullWire pr, string title, string head, string baseBranch, string body)
    {
        var slug = $"{repository.Owner}/{repository.Name}";
        var author = pr.User?.Login ?? "";
        var prTitle = pr.Title ?? title;
        var prBody = pr.Body ?? body;
        var headSha = pr.Head?.Sha ?? "";
        var baseSha = pr.Base?.Sha ?? "";
        var stateText = pr.State ?? "open";
        var revision = GitHubHttpClient.Hash(JsonSerializer.Serialize(new PullRequestRevisionPayload(repository.RepositoryId, pr.Number, headSha, baseSha, pr.MergeCommitSha, stateText, pr.Draft), PluginsPascalJsonContext.Default.PullRequestRevisionPayload));
        return AttachCreatedBranches(new GitHubPrState
        {
            RepositoryId = repository.RepositoryId,
            Repository = slug,
            Number = pr.Number,
            Title = prTitle,
            Body = prBody,
            FencedBody = GitHubPrState.FenceUntrustedBody(slug, repository.RepositoryId, pr.Number, author, prTitle, prBody),
            Url = pr.HtmlUrl ?? $"https://github.com/{slug}/pull/{pr.Number}",
            IsOpen = string.Equals(stateText, "open", StringComparison.OrdinalIgnoreCase),
            IsDraft = pr.Draft,
            Merged = pr.Merged,
            Author = author,
            Revision = revision,
        }, pr, head, baseBranch, headSha, baseSha);
    }

    private GitHubPrState AttachCreatedBranches(GitHubPrState state, GitHubPullWire pr, string head, string baseBranch, string headSha, string baseSha) => state with
    {
        HeadBranch = pr.Head?.Ref ?? head,
        BaseBranch = pr.Base?.Ref ?? baseBranch,
        HeadSha = headSha,
        BaseSha = baseSha,
        MergeSha = pr.MergeCommitSha,
        CiSha = headSha,
        CreatedAt = pr.CreatedAt ?? http.Time.GetUtcNow(),
        UpdatedAt = pr.UpdatedAt,
        ObservedAt = http.Time.GetUtcNow(),
    };

    public Task<GitHubComment> CommentOnPullRequestAsync(GitHubRepository repository, int prNumber, string body, CancellationToken cancellationToken)
        => issuesClient.CommentOnIssueAsync(repository, prNumber, body, cancellationToken);

    public async Task<GitHubComment> ReplyToReviewCommentAsync(GitHubRepository repository, int prNumber, long commentId, string body, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(commentId, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        using var activity = GitHubHttpClient.Activities.StartActivity("github.reply_review_comment");
        activity?.SetTag("github.repository.id", repository.RepositoryId).SetTag("github.pull_request.number", prNumber).SetTag("github.comment.id", commentId);

        var payloadJson = JsonSerializer.Serialize(new CreateCommentPayload(body), PluginsPascalJsonContext.Default.CreateCommentPayload);
        var responseBody = await http.SendWriteJsonAsync(repository, GitHubWriteScope.PullRequestsWrite, HttpMethod.Post,
            $"{repository.RepositoryPath}/pulls/{prNumber}/comments/{commentId.ToString(CultureInfo.InvariantCulture)}/replies",
            payloadJson, "GitHub refused replying to the review comment.", "GitHub review comment reply could not be created.", cancellationToken).ConfigureAwait(false);
        var created = JsonSerializer.Deserialize(responseBody, PluginsPascalJsonContext.Default.GitHubCommentWire) ?? throw GitHubHttpClient.InvalidEvidence();
        var slug = $"{repository.Owner}/{repository.Name}";
        var author = created.User?.Login ?? "reviewer";
        var commentBody = created.Body ?? body;
        return new GitHubComment(created.Id, author, commentBody, GitHubIssueState.FenceUntrustedComment(slug, repository.RepositoryId, prNumber, created.Id, author, commentBody), created.HtmlUrl ?? "", created.CreatedAt ?? http.Time.GetUtcNow(), created.Path, created.Line);
    }

    public async Task<GitHubReview> SubmitReviewAsync(
        GitHubRepository repository, int prNumber, string headSha, GitHubReviewVerdict verdict, string body, GitHubInlineComment[]? comments, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prNumber, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(headSha);
        using var activity = GitHubHttpClient.Activities.StartActivity("github.submit_review");
        activity?.SetTag("github.repository.id", repository.RepositoryId).SetTag("github.pull_request.number", prNumber);

        var reviewEvent = verdict switch { GitHubReviewVerdict.Approve => "APPROVE", GitHubReviewVerdict.RequestChanges => "REQUEST_CHANGES", _ => "COMMENT" };
        var inlineComments = comments is { Length: > 0 } ? comments.Select(static c => new SubmitReviewCommentPayload(c.Path, c.Line, "RIGHT", c.Body)).ToArray() : null;
        var payloadJson = JsonSerializer.Serialize(new SubmitReviewPayload(headSha, string.IsNullOrEmpty(body) ? null : body, reviewEvent, inlineComments), PluginsPascalJsonContext.Default.SubmitReviewPayload);
        var responseBody = await http.SendWriteJsonAsync(repository, GitHubWriteScope.PullRequestsWrite, HttpMethod.Post,
            $"{repository.RepositoryPath}/pulls/{prNumber}/reviews", payloadJson, "GitHub refused submitting the pull request review.", "GitHub pull request review could not be submitted.", cancellationToken).ConfigureAwait(false);
        var created = JsonSerializer.Deserialize(responseBody, PluginsPascalJsonContext.Default.GitHubReviewWire) ?? throw GitHubHttpClient.InvalidEvidence();
        var slug = $"{repository.Owner}/{repository.Name}";
        var reviewer = created.User?.Login ?? "";
        var reviewBody = created.Body ?? body;
        return new GitHubReview(created.Id, reviewer, verdict, reviewBody, GitHubPrState.FenceUntrustedReview(slug, repository.RepositoryId, prNumber, created.Id, reviewer, reviewBody), created.CommitId ?? headSha, created.SubmittedAt ?? http.Time.GetUtcNow(), created.HtmlUrl ?? "");
    }

    public async Task MarkPullRequestReadyForReviewAsync(GitHubRepository repository, int prNumber, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prNumber, 1);
        var pull = await pullsClient.ReadPullAsync(repository, prNumber, cancellationToken).ConfigureAwait(false);
        var nodeId = pull.NodeId is { Length: > 0 } id ? id : throw new GitHubUnavailableException($"Pull request #{prNumber} did not expose a GraphQL node_id.");
        var payloadJson = JsonSerializer.Serialize(
            new GraphQlReadyForReviewPayload("mutation($id: ID!) { markPullRequestReadyForReview(input: { pullRequestId: $id }) { pullRequest { id isDraft } } }", new GraphQlReadyForReviewVariables(nodeId)),
            PluginsPascalJsonContext.Default.GraphQlReadyForReviewPayload);
        await http.SendWriteJsonAsync(repository, GitHubWriteScope.PullRequestsWrite, HttpMethod.Post, "graphql", payloadJson,
            "GitHub refused marking the pull request ready for review.", "GitHub pull request could not be marked ready for review.", cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> MergePullRequestAsync(GitHubRepository repository, int prNumber, GitHubMergeMethod method, string expectedHeadSha, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prNumber, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedHeadSha);
        using var activity = GitHubHttpClient.Activities.StartActivity("github.merge_pull_request");
        activity?.SetTag("github.repository.id", repository.RepositoryId).SetTag("github.pull_request.number", prNumber);

        var mergeMethod = method switch { GitHubMergeMethod.Merge => "merge", GitHubMergeMethod.Rebase => "rebase", _ => "squash" };
        var payloadJson = JsonSerializer.Serialize(new MergePullRequestPayload(expectedHeadSha, mergeMethod), PluginsPascalJsonContext.Default.MergePullRequestPayload);
        var responseBody = await http.SendWriteJsonAsync(repository, GitHubWriteScope.PullRequestsWrite, HttpMethod.Put, $"{repository.RepositoryPath}/pulls/{prNumber}/merge", payloadJson, "GitHub refused merging the pull request.", "GitHub pull request could not be merged.", cancellationToken).ConfigureAwait(false);
        var result = JsonSerializer.Deserialize(responseBody, PluginsPascalJsonContext.Default.GitHubMergeResultWire) ?? throw GitHubHttpClient.InvalidEvidence();
        if (!result.Merged) { throw new GitHubUnavailableException($"GitHub did not merge pull request #{prNumber}: {result.Message}"); }
        return string.IsNullOrWhiteSpace(result.Sha) ? expectedHeadSha : result.Sha;
    }

    public Task ClosePullRequestAsync(GitHubRepository repository, int prNumber, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prNumber, 1);
        var payloadJson = JsonSerializer.Serialize(new ClosePullRequestPayload("closed"), PluginsPascalJsonContext.Default.ClosePullRequestPayload);
        return http.SendWriteJsonAsync(repository, GitHubWriteScope.PullRequestsWrite, HttpMethod.Patch, $"{repository.RepositoryPath}/pulls/{prNumber}", payloadJson, "GitHub refused closing the pull request.", "GitHub pull request could not be closed.", cancellationToken);
    }

    internal static GitHubReviewVerdict ParseReviewVerdict(string? state) => state?.ToLowerInvariant() switch
    {
        "approved" => GitHubReviewVerdict.Approve,
        "changes_requested" => GitHubReviewVerdict.RequestChanges,
        _ => GitHubReviewVerdict.Comment,
    };
}
