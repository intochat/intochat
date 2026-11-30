using System.Net;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Tests.Support.Fakes.GitHub;
using Xunit;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Tests.Unit;

// The real source's review evidence over HTTP: besides the inline comments it carries the bodies of submitted reviews, on every
// page, so a caller that marks its reviews sees what it posted. A reviews list it cannot read is unknown (null), never empty.
public sealed class GitHubReviewEvidenceHttpFacts
{
    private const string Head = "1111111111111111111111111111111111111111";
    private const string Base = "2222222222222222222222222222222222222222";
    private static readonly GitHubRepository Repo = new("b/connection/github/main", 0, 0, 12345, "intochat", "os", "pat");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EvidenceCarriesReviewBodiesFromEveryPage()
    {
        var evidence = await Read(reviewPage => reviewPage switch
        {
            1 => Json(new[] { new { id = 1L, user = new { login = "alice" }, body = "Looks fine." } }, next: true),
            _ => Json(new object[] { new { id = 2L, user = new { login = "script" }, body = $"Findings.\n\n<!-- intochat review {Head} -->" }, new { id = 3L, user = new { login = "bob" }, body = "" } }),
        });

        Assert.True(evidence.Complete);
        var reviews = Assert.IsType<GitHubReviewComment[]>(evidence.ReviewComments);
        Assert.Equal(["Looks fine.", $"Findings.\n\n<!-- intochat review {Head} -->"], reviews.Select(r => r.Body));
        Assert.All(reviews, r => Assert.Null(r.Path));
    }

    [Fact]
    public async Task UnreadableReviewsAreUnknownNotEmpty()
    {
        var evidence = await Read(_ => Json(new { message = "not a list" }));

        Assert.Null(evidence.ReviewComments);
    }

    private static async Task<GitHubReviewEvidence> Read(Func<int, HttpResponseMessage> reviews)
    {
        using var handler = new DelegateHttpHandler(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            return path switch
            {
                "/repos/intochat/os/pulls/7" => Json(new
                {
                    number = 7,
                    state = "open",
                    draft = false,
                    changed_files = 1,
                    merge_commit_sha = (string?)null,
                    head = new { sha = Head },
                    @base = new { sha = Base, repo = new { id = 12345L, name = "os", owner = new { login = "intochat" } } },
                }),
                _ when path.StartsWith("/repos/intochat/os/pulls/7/files", StringComparison.Ordinal) =>
                    Json(new[] { new { filename = "a.cs", status = "modified", additions = 1, deletions = 0, sha = Head, patch = "+x" } }),
                _ when path.StartsWith("/repos/intochat/os/pulls/7/comments", StringComparison.Ordinal) => Json(Array.Empty<object>()),
                _ when path.StartsWith("/repos/intochat/os/pulls/7/reviews", StringComparison.Ordinal) =>
                    reviews(int.Parse(path[(path.LastIndexOf("page=", StringComparison.Ordinal) + 5)..], System.Globalization.CultureInfo.InvariantCulture)),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        });
        var registration = new GitHubAppRegistration(new FakeGitHub());
        using var tokens = new GitHubInstallationTokens(registration, handler, TimeProvider.System);
        using var source = new GitHubRepositorySource(tokens, handler, TimeProvider.System);
        var snapshot = new PullRequestSnapshot(7, "Change", "https://github.com/intochat/os/pull/7", true, false, Head, Base, null, Head, [], true,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "r1", "c1", RepositoryId: 12345);
        using (GitHubCredentialScope.UsePersonalAccessToken(Repo.Key, "github_pat_review_evidence_test"))
        {
            return await source.GetReviewEvidenceAsync(Repo, snapshot, Ct);
        }
    }

    private static HttpResponseMessage Json(object payload, bool next = false)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json") };
        if (next) { response.Headers.Add("Link", "<https://api.github.com/repos/intochat/os/pulls/7/reviews?per_page=100&page=2>; rel=\"next\""); }
        return response;
    }

    private sealed class DelegateHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }
}
