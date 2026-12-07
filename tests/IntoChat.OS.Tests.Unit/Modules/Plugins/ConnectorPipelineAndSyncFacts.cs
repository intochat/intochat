using System.Net;
using System.Text;
using IntoChat.OS.Modules.Infrastructure.Contracts.Http;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.Plugins;

public sealed class ConnectorPipelineAndSyncFacts
{
    [Fact]
    public async Task BoundedResponseDelegatingHandler_rejects_oversized_response_and_allows_small_response()
    {
        using var okHandler = new BoundedResponseDelegatingHandler(maxBytes: 16)
        {
            InnerHandler = new StubHttpHandler(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("hello", Encoding.UTF8, "text/plain")
            })
        };
        using var okClient = new HttpClient(okHandler);
        using var okRes = await okClient.GetAsync("https://example.test/ok", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);

        using var bigHandler = new BoundedResponseDelegatingHandler(maxBytes: 4)
        {
            InnerHandler = new StubHttpHandler(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("0123456789", Encoding.UTF8, "text/plain")
            })
        };
        using var bigClient = new HttpClient(bigHandler);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            bigClient.GetAsync("https://example.test/big", TestContext.Current.CancellationToken));
    }

    private sealed class StubHttpHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(response);
    }
}
