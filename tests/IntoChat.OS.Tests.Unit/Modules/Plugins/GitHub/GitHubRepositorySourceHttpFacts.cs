using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using DigitalBrain.Testing;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Tests.Unit;

public sealed class GitHubRepositorySourceHttpFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WriteAndReadOperations_UseIEgressHttpWithoutOctokit_WithExpectedHeadersAndPayloads()
    {
        var recorded = new ConcurrentQueue<RecordedHttpRequest>();
        var branchExists = false;
        using var handler = new StubHttpMessageHandler(async (request, ct) =>
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(ct);
            recorded.Enqueue(new RecordedHttpRequest(
                request.Method.Method,
                request.RequestUri!.PathAndQuery,
                request.Headers.Authorization?.Parameter ?? string.Empty,
                request.Headers.TryGetValues("X-GitHub-Api-Version", out var versions) ? string.Join(",", versions) : string.Empty,
                body));

            var path = request.RequestUri.PathAndQuery;
            if (request.Method == HttpMethod.Get && path == "/repos/intochat/os")
            {
                return JsonResponse(HttpStatusCode.OK, """{"default_branch":"main"}""");
            }

            if (request.Method == HttpMethod.Post && path == "/repos/intochat/os/issues/7/comments")
            {
                return JsonResponse(HttpStatusCode.Created, """
                    {"id":901,"body":"LGTM comment","html_url":"https://github.com/intochat/os/issues/7#issuecomment-901","user":{"login":"ino-bot"},"created_at":"2026-12-10T12:00:00Z"}
                    """);
            }

            if (request.Method == HttpMethod.Patch && path == "/repos/intochat/os/git/refs/heads/feat/http")
            {
                if (!branchExists)
                {
                    return JsonResponse(HttpStatusCode.NotFound, """{"message":"Reference does not exist"}""");
                }
                return JsonResponse(HttpStatusCode.OK, """{"ref":"refs/heads/feat/http"}""");
            }

            if (request.Method == HttpMethod.Post && path == "/repos/intochat/os/git/refs")
            {
                branchExists = true;
                return JsonResponse(HttpStatusCode.Created, """{"ref":"refs/heads/feat/http"}""");
            }

            if (request.Method == HttpMethod.Post && path == "/repos/intochat/os/pulls")
            {
                return JsonResponse(HttpStatusCode.Created, """
                    {
                      "number": 42,
                      "node_id": "PR_kwDO123",
                      "state": "open",
                      "draft": false,
                      "merged": false,
                      "title": "Thin IEgress GitHub Twin",
                      "body": "Drops Octokit",
                      "html_url": "https://github.com/intochat/os/pull/42",
                      "user": { "login": "vhorb" },
                      "head": { "ref": "feat/http", "sha": "1111111111111111111111111111111111111111" },
                      "base": { "ref": "main", "sha": "2222222222222222222222222222222222222222" },
                      "created_at": "2026-12-10T12:05:00Z"
                    }
                    """);
            }

            if (request.Method == HttpMethod.Post && path == "/repos/intochat/os/pulls/42/comments/55/replies")
            {
                return JsonResponse(HttpStatusCode.Created, """
                    {"id":902,"body":"Addressed in latest commit","html_url":"https://github.com/intochat/os/pull/42#discussion_r902","user":{"login":"ino-bot"},"path":"src/Foo.cs","line":14,"created_at":"2026-12-10T12:06:00Z"}
                    """);
            }

            if (request.Method == HttpMethod.Post && path == "/repos/intochat/os/pulls/42/reviews")
            {
                return JsonResponse(HttpStatusCode.OK, """
                    {"id":777,"state":"CHANGES_REQUESTED","body":"Rename temp variables","html_url":"https://github.com/intochat/os/pull/42#pullrequestreview-777","commit_id":"1111111111111111111111111111111111111111","user":{"login":"ino-bot"},"submitted_at":"2026-12-10T12:07:00Z"}
                    """);
            }

            if (request.Method == HttpMethod.Put && path == "/repos/intochat/os/pulls/42/merge")
            {
                return JsonResponse(HttpStatusCode.OK, """{"sha":"3333333333333333333333333333333333333333","merged":true,"message":"Pull Request successfully merged"}""");
            }

            return JsonResponse(HttpStatusCode.NotFound, """{"message":"Not mocked"}""");
        });

        var egress = new HandlerEgress(handler);
        using var tokens = new GitHubInstallationTokens(new GitHubAppRegistration(new IntoChat.OS.Tests.Support.Fakes.GitHub.FakeGitHub()), handler, TimeProvider.System);
        var source = new GitHubRepositorySource(tokens, egress, TimeProvider.System);
        var repository = new GitHubRepository("conn-pat", 0, 0, 1001, "intochat", "os", AuthKind: "pat");

        using var patScope = GitHubCredentialScope.UsePersonalAccessToken("conn-pat", "ghp_test_token_123");

        var defaultBranch = await source.GetDefaultBranchAsync(repository, Ct);
        Assert.Equal("main", defaultBranch);

        var comment = await source.CommentOnIssueAsync(repository, 7, "LGTM comment", Ct);
        Assert.Equal(901, comment.Id);
        Assert.Equal("ino-bot", comment.Author);

        // First push gets 404 on PATCH /git/refs/heads/... and falls back to POST /git/refs; second push updates via PATCH.
        await source.PushBranchAsync(repository, "refs/heads/feat/http", "1111111111111111111111111111111111111111", Ct);
        await source.PushBranchAsync(repository, "feat/http", "1111111111111111111111111111111111111111", Ct);

        var pr = await source.CreatePullRequestAsync(repository, "Thin IEgress GitHub Twin", "feat/http", "main", "Drops Octokit", draft: false, Ct);
        Assert.Equal(42, pr.Number);
        Assert.Equal("1111111111111111111111111111111111111111", pr.HeadSha);

        var reply = await source.ReplyToReviewCommentAsync(repository, 42, 55, "Addressed in latest commit", Ct);
        Assert.Equal(902, reply.Id);
        Assert.Equal("src/Foo.cs", reply.Path);

        var review = await source.SubmitReviewAsync(
            repository,
            42,
            "1111111111111111111111111111111111111111",
            GitHubReviewVerdict.RequestChanges,
            "Rename temp variables",
            [new GitHubInlineComment("src/Foo.cs", 14, "Use explicit identifier")],
            Ct);
        Assert.Equal(777, review.Id);
        Assert.Equal(GitHubReviewVerdict.RequestChanges, review.Verdict);

        var mergedSha = await source.MergePullRequestAsync(
            repository,
            42,
            GitHubMergeMethod.Squash,
            "1111111111111111111111111111111111111111",
            Ct);
        Assert.Equal("3333333333333333333333333333333333333333", mergedSha);

        Assert.All(egress.Names, static clientName => Assert.Equal(GitHubRepositorySource.HttpClientName, clientName));
        var requests = recorded.ToArray();
        Assert.Equal(9, requests.Length);
        Assert.All(requests, static req =>
        {
            Assert.Equal("ghp_test_token_123", req.BearerToken);
            Assert.Equal("2022-11-28", req.ApiVersion);
        });

        using var reviewDoc = JsonDocument.Parse(requests.Single(r => r.Path == "/repos/intochat/os/pulls/42/reviews").Body);
        Assert.Equal("REQUEST_CHANGES", reviewDoc.RootElement.GetProperty("event").GetString());
        Assert.Equal("RIGHT", reviewDoc.RootElement.GetProperty("comments")[0].GetProperty("side").GetString());

        using var mergeDoc = JsonDocument.Parse(requests.Single(r => r.Path == "/repos/intochat/os/pulls/42/merge").Body);
        Assert.Equal("squash", mergeDoc.RootElement.GetProperty("merge_method").GetString());
        Assert.Equal("1111111111111111111111111111111111111111", mergeDoc.RootElement.GetProperty("sha").GetString());
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string json)
        => new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private sealed record RecordedHttpRequest(string Method, string Path, string BearerToken, string ApiVersion, string Body);

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request, cancellationToken);
    }
}
