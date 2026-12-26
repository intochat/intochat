using Linear.Software.Linear.Contracts;
using System.Net;
using System.Text;
using Linear.Software.Linear.Internal;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace Linear.Software.Linear.Specs;

[Binding]
public sealed class LinearConnectorSteps : IAsyncDisposable
{
    private SoftwareTestHarness<LinearSoftware>? _harness;
    private FakeLinearHandler? _handler;

    [When(@"""(.*)"" syncs LinearTeam ""(.*)"" with issue ""(.*)"" in state ""(.*)""")]
    public async Task WhenSyncsLinearTeam(string user, string teamKey, string issueId, string stateName)
    {
        _handler = new FakeLinearHandler(issueId, stateName);
        _harness = await SoftwareTestHarness<LinearSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.AddSingleton(_handler);
                services.AddHttpClient<LinearGraphQlClient>($"{LinearSoftware.PackageId.FullName}:{nameof(LinearGraphQlClient)}")
                    .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<FakeLinearHandler>());
            });

        var count = await _harness.Get<ILinearTeam>(teamKey).SyncIssuesAsync();
        Assert.Equal(1, count);
    }

    [Then(@"LinearTeam emits LinearIssueUpdated for ""(.*)""")]
    public void ThenEmitsLinearIssueUpdated(string issueId)
        => Assert.Contains(_harness!.EmittedSignals<LinearIssueUpdated>(), s => s.Identifier == issueId);

    [Then(@"LinearGraphQlClient authenticates via slot ""(.*)"" without reading raw keys")]
    public void ThenAuthenticatesViaSlot(string slotName)
        => Assert.Contains(slotName, _handler!.LastAuthHeader ?? string.Empty, StringComparison.Ordinal);

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeLinearHandler(string issueId, string stateName) : HttpMessageHandler
    {
        public string? LastAuthHeader { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastAuthHeader = request.Headers.TryGetValues("Authorization", out var vals)
                ? string.Join(",", vals)
                : null;
            var json = $"{{\"data\":{{\"issues\":{{\"nodes\":[{{\"identifier\":\"{issueId}\",\"title\":\"Ship Slice 7\",\"state\":{{\"name\":\"{stateName}\"}}}}]}}}}}}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
