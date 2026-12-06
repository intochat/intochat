using System.Net;
using System.Text;
using IntoChat.OS.Modules.Infrastructure.Contracts.Http;
using IntoChat.OS.Modules.Plugins.Contracts.Sync;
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

    [Fact]
    public async Task ExternalSyncRunner_advances_cursor_and_folds_deltas_incrementally()
    {
        var t1 = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        var t2 = t1.AddMinutes(5);
        var source = new StubDeltaSource([(Id: "ISS-1", UpdatedAt: t1), (Id: "ISS-2", UpdatedAt: t2)]);

        var initial = new ExternalSyncSnapshot<int>(0, null);
        var next = await ExternalSyncRunner.SyncOnceAsync(
            initial,
            source,
            apply: (count, _) => count + 1,
            timestampOf: d => d.UpdatedAt,
            TestContext.Current.CancellationToken);

        Assert.Equal(2, next.State);
        Assert.Equal(t2, next.Cursor);
    }

    private sealed class StubHttpHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(response);
    }

    private sealed class StubDeltaSource(IReadOnlyList<(string Id, DateTimeOffset UpdatedAt)> deltas)
        : IExternalDeltaSource<(string Id, DateTimeOffset UpdatedAt)>
    {
        public ValueTask<IReadOnlyList<(string Id, DateTimeOffset UpdatedAt)>> FetchDeltasSinceAsync(
            DateTimeOffset? since,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(deltas);
    }
}
