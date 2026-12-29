using System.Net;
using System.Text;
using Google.Software.Gmail.Contracts;
using Google.Software.Gmail.Internal;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace Google.Software.Gmail.Specs;

[Binding]
public sealed class GmailConnectorSteps : IAsyncDisposable
{
    private SoftwareTestHarness<GmailSoftware>? _harness;

    [When(@"""(.*)"" syncs GmailMailbox ""(.*)"" with thread ""(.*)"" from ""(.*)""")]
    public async Task WhenSyncsGmailMailbox(string user, string mailbox, string threadId, string sender)
    {
        _harness = await SoftwareTestHarness<GmailSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.AddSingleton(new FakeGmailHandler(threadId, sender));
                services.AddHttpClient<GmailApiClient>($"{GmailSoftware.PackageId.FullName}:{nameof(GmailApiClient)}")
                    .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<FakeGmailHandler>());
            });

        var count = await _harness.Get<IGmailMailbox>(mailbox).SyncInboxAsync();
        Assert.Equal(1, count);
    }

    [Then(@"GmailMailbox emits EmailThreadArrived for thread ""(.*)""")]
    public void ThenEmitsEmailThreadArrived(string threadId)
        => Assert.Contains(_harness!.EmittedSignals<EmailThreadArrived>(), s => s.ThreadId == threadId);

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeGmailHandler(string threadId, string sender) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = $"{{\"threads\":[{{\"id\":\"{threadId}\",\"subject\":\"Q4 Update\",\"sender\":\"{sender}\"}}]}}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
