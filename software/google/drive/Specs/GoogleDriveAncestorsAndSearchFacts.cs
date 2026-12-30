using System.Net;
using System.Text;
using Google.Software.Drive.Contracts;
using Google.Software.Drive.Internal;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Google.Software.Drive.Specs;

public sealed class GoogleDriveAncestorsAndSearchFacts
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 30, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetAncestorsAndSearchWithin_TraversesParentChainAndRespectsTtlAndInvalidation()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(FixedNow);
        var requests = 0;
        var handler = new StubHandler(req =>
        {
            Interlocked.Increment(ref requests);
            var url = req.RequestUri!.ToString();
            if (url.Contains("files/root", StringComparison.Ordinal))
            {
                return Json("""{"id":"root-id","name":"My Drive","mimeType":"application/vnd.google-apps.folder"}""");
            }
            if (url.Contains("files/folder-a", StringComparison.Ordinal))
            {
                return Json("""{"id":"folder-a","name":"Projects","mimeType":"application/vnd.google-apps.folder","parents":["root-id"]}""");
            }
            if (url.Contains("files/file-1", StringComparison.Ordinal))
            {
                return Json("""{"id":"file-1","name":"spec.md","mimeType":"text/markdown","parents":["folder-a"]}""");
            }
            if (url.Contains("files?q=", StringComparison.Ordinal))
            {
                return Json("""{"files":[{"id":"file-1","name":"spec.md","mimeType":"text/markdown","parents":["folder-a"]},{"id":"file-2","name":"other.md","mimeType":"text/markdown","parents":["root-id"]}]}""");
            }
            if (req.Method == HttpMethod.Post)
            {
                return Json("""{"id":"file-1","name":"spec.md","mimeType":"text/markdown"}""");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new StubHttpClient(handler);
        var client = new GoogleDriveApiClient(http, Options.Create(new GoogleDriveOptions()), clock);

        var ancestors = await client.GetAncestorsAsync(new ItemId("file-1"), ct);
        Assert.Equal(2, ancestors.Count);
        Assert.Equal("root-id", ancestors[0].Id.Value);
        Assert.Equal("folder-a", ancestors[1].Id.Value);

        var countBeforeCached = Volatile.Read(ref requests);
        _ = await client.StatAsync(new ItemId("file-1"), ct);
        Assert.Equal(countBeforeCached, Volatile.Read(ref requests));

        var searchWithin = await client.SearchAsync(new SearchQuery("md", Within: new ItemId("folder-a")), ct);
        Assert.Single(searchWithin.Items);
        Assert.Equal("file-1", searchWithin.Items[0].Id.Value);

        // Advance past 5-minute TTL -> cache expires and re-fetches.
        clock.Advance(GoogleDriveApiClient.NodeCacheTtl + TimeSpan.FromSeconds(1));
        var beforeExpired = Volatile.Read(ref requests);
        _ = await client.StatAsync(new ItemId("file-1"), ct);
        Assert.True(Volatile.Read(ref requests) > beforeExpired);

        // Delete invalidates cache.
        _ = await client.ExecuteWriteAsync(new WritePlan(WriteKind.Delete, Source: new ItemId("file-1"), TargetFolder: null, Name: null), ct);
        var beforeAfterDelete = Volatile.Read(ref requests);
        _ = await client.StatAsync(new ItemId("file-1"), ct);
        Assert.True(Volatile.Read(ref requests) > beforeAfterDelete);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class StubHttpClient(HttpMessageHandler handler) : HttpClient(handler);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
