using System.Net;
using System.Text;
using GitHub.Software.GitHub.Contracts;
using GitHub.Software.GitHub.Internal;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace GitHub.Software.GitHub.Specs;

[Binding]
public sealed class GitHubConnectorSteps : IAsyncDisposable
{
    private SoftwareTestHarness<GitHubSoftware>? _harness;
    private FakeGitHubHandler? _handler;

    [When(@"""(.*)"" syncs GitHubRepo ""(.*)"" with (\d+) new PR #(\d+)")]
    public async Task WhenSyncsGitHubRepo(string user, string repo, int _, int prNumber)
    {
        _handler = new FakeGitHubHandler(prNumber);
        _harness = await SoftwareTestHarness<GitHubSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.AddSingleton(_handler);
                services.AddHttpClient<GitHubApiClient>($"{GitHubSoftware.PackageId.FullName}:{nameof(GitHubApiClient)}")
                    .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<FakeGitHubHandler>());
            });

        var count = await _harness.Get<IGitHubRepo>(repo).SyncAsync();
        Assert.Equal(1, count);
    }

    [Then(@"GitHubRepo emits GitHubPrOpened for PR #(\d+)")]
    public void ThenEmitsGitHubPrOpened(int prNumber)
        => Assert.Contains(_harness!.EmittedSignals<GitHubPrOpened>(), s => s.Number == prNumber);

    [Then(@"GitHubPullRequest\.SubmitReviewAsync authenticates via slot ""(.*)"" without reading raw keys")]
    public async Task ThenSubmitReviewAuthenticatesViaSlot(string slotName)
    {
        await _harness!.Get<IGitHubPullRequest>("intochat/intochat/pulls/42").SubmitReviewAsync("APPROVE", "LGTM");
        Assert.Contains(slotName, _handler!.LastAuthHeader ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal("APPROVE", await _harness.Get<IGitHubPullRequest>("intochat/intochat/pulls/42").LastVerdictAsync());
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeGitHubHandler(int prNumber) : HttpMessageHandler
    {
        public string? LastAuthHeader { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastAuthHeader = request.Headers.Authorization?.ToString();
            if (request.Method == HttpMethod.Get)
            {
                var json = $"[{{\"number\":{prNumber},\"title\":\"Slice 7\",\"user\":{{\"login\":\"alice\"}},\"head\":{{\"sha\":\"abc123\"}}}}]";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            });
        }
    }
}
