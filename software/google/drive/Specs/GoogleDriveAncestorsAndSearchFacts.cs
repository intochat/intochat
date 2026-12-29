using System.Diagnostics;
using System.Net;
using System.Text;
using Google.Software.Drive.Contracts;
using Google.Software.Drive.Internal;
using IntoChat.Sdk.Storage;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Google.Software.Drive.Specs;

public sealed class GoogleDriveAncestorsAndSearchFacts
{
    [Fact]
    public async Task HundredHitSearchAndParallelAncestorsMemoizeFoldersCacheRootAndBeatTimeout()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new CountingDriveHandler(perRequestDelayMs: 25);

        await using var harness = await SoftwareTestHarness<GoogleDriveSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "alice",
            configureFakes: services =>
            {
                services.AddSingleton(handler);
                services.AddHttpClient<GoogleDriveApiClient>()
                    .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<CountingDriveHandler>());
            },
            ct: ct);

        var drive = harness.Get<IGoogleDriveStorage>();

        using var searchTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        searchTimeout.CancelAfter(TimeSpan.FromSeconds(5));

        var sw = Stopwatch.StartNew();
        var page = await drive.Search(new SearchQuery("report", PageSize: 100), searchTimeout.Token);
        var ancestors = await drive.ResolveAncestorsBatchAsync(
            page.Items,
            maxConcurrency: StorageExtensions.DefaultMaxAncestorConcurrency,
            ct: searchTimeout.Token);
        sw.Stop();

        Assert.Equal(100, page.Items.Count);
        Assert.Equal(100, ancestors.Length);

        for (var i = 0; i < 100; i++)
        {
            Assert.Equal($"file-{i}", page.Items[i].Id.Value);
            var folderIdx = i % 5;
            var deptIdx = folderIdx % 2;
            var chain = ancestors[i];
            Assert.Equal(3, chain.Count);
            Assert.Equal("root-actual-id", chain[0].Id.Value);
            Assert.Equal($"dept-{deptIdx}", chain[1].Id.Value);
            Assert.Equal($"sub-{folderIdx}", chain[2].Id.Value);
        }

        // Root lookup is cached to a single HTTP call across all 100 ancestor resolutions.
        Assert.Equal(1, handler.RootRequests);

        // 5 unique leaf folders + 2 unique department folders = 7 unique folder metadata fetches total.
        // Zero per-file metadata fetches because SearchAsync cached item parents from the search response.
        Assert.Equal(7, handler.MetadataRequests);
        Assert.Equal(0, handler.FileMetadataRequests);

        // Concurrent Ancestors calls interleave through Orleans [ReadOnly] attribute.
        Assert.True(handler.PeakConcurrency > 1, $"Expected concurrent Drive metadata requests via [ReadOnly], observed peak {handler.PeakConcurrency}.");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Expected 100-hit search + ancestors to finish well under 5s, took {sw.ElapsedMilliseconds}ms.");
    }

    [Fact]
    public async Task FolderScopedSearchReusesParentsWithoutPerHitMetadataFetchesAndPreservesOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new CountingDriveHandler(perRequestDelayMs: 10);

        await using var harness = await SoftwareTestHarness<GoogleDriveSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "alice",
            configureFakes: services =>
            {
                services.AddSingleton(handler);
                services.AddHttpClient<GoogleDriveApiClient>()
                    .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<CountingDriveHandler>());
            },
            ct: ct);

        var drive = harness.Get<IGoogleDriveStorage>();

        var page = await drive.Search(new SearchQuery("report", Within: new ItemId("dept-0"), PageSize: 100), ct);

        // Folders sub-0, sub-2, sub-4 belong to dept-0 (i % 5 in {0, 2, 4} => 60 out of 100 files).
        var expectedIds = Enumerable.Range(0, 100)
            .Where(static i => i % 5 % 2 == 0)
            .Select(static i => $"file-{i}")
            .ToArray();

        Assert.Equal(expectedIds, page.Items.Select(static x => x.Id.Value).ToArray());

        // Zero item-level metadata calls because SearchAsync reused parents from the files list response.
        Assert.Equal(0, handler.FileMetadataRequests);
        // Only the 5 unique sub-folders were fetched once each (dept-0/dept-1 not even needed once parent matches or hits dept-1->root).
        Assert.True(handler.MetadataRequests <= 7, $"Expected at most 7 unique folder metadata fetches, got {handler.MetadataRequests}.");
        Assert.Equal(1, handler.RootRequests);
    }

    private sealed class CountingDriveHandler(int perRequestDelayMs) : HttpMessageHandler
    {
        private readonly Dictionary<string, (string Name, string MimeType, string[] Parents)> _folders = new(StringComparer.Ordinal)
        {
            ["dept-0"] = ("Engineering", "application/vnd.google-apps.folder", ["root-actual-id"]),
            ["dept-1"] = ("Finance", "application/vnd.google-apps.folder", ["root-actual-id"]),
            ["sub-0"] = ("Sub 0", "application/vnd.google-apps.folder", ["dept-0"]),
            ["sub-1"] = ("Sub 1", "application/vnd.google-apps.folder", ["dept-1"]),
            ["sub-2"] = ("Sub 2", "application/vnd.google-apps.folder", ["dept-0"]),
            ["sub-3"] = ("Sub 3", "application/vnd.google-apps.folder", ["dept-1"]),
            ["sub-4"] = ("Sub 4", "application/vnd.google-apps.folder", ["dept-0"]),
        };

        private int _rootRequests;
        private int _metadataRequests;
        private int _fileMetadataRequests;
        private int _active;
        private int _peak;

        public int RootRequests => Volatile.Read(ref _rootRequests);
        public int MetadataRequests => Volatile.Read(ref _metadataRequests);
        public int FileMetadataRequests => Volatile.Read(ref _fileMetadataRequests);
        public int PeakConcurrency => Volatile.Read(ref _peak);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var active = Interlocked.Increment(ref _active);
            UpdatePeak(active);
            try
            {
                if (perRequestDelayMs > 0)
                {
                    await Task.Delay(perRequestDelayMs, cancellationToken);
                }

                var uri = request.RequestUri?.ToString() ?? string.Empty;

                if (uri.Contains("files/root", StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref _rootRequests);
                    return JsonResponse("""{"id":"root-actual-id","name":"My Drive","mimeType":"application/vnd.google-apps.folder"}""");
                }

                if (uri.Contains("files?q=", StringComparison.Ordinal))
                {
                    var sb = new StringBuilder("{\"files\":[");
                    for (var i = 0; i < 100; i++)
                    {
                        if (i > 0)
                        {
                            sb.Append(',');
                        }

                        sb.Append("{\"id\":\"file-").Append(i)
                            .Append("\",\"name\":\"report-").Append(i)
                            .Append(".md\",\"mimeType\":\"text/markdown\",\"size\":\"128\",\"parents\":[\"sub-")
                            .Append(i % 5).Append("\"]}");
                    }

                    sb.Append("]}");
                    return JsonResponse(sb.ToString());
                }

                const string marker = "files/";
                var markerIdx = uri.IndexOf(marker, StringComparison.Ordinal);
                if (markerIdx >= 0)
                {
                    var rest = uri[(markerIdx + marker.Length)..];
                    var qIdx = rest.IndexOf('?');
                    var id = Uri.UnescapeDataString(qIdx >= 0 ? rest[..qIdx] : rest);

                    Interlocked.Increment(ref _metadataRequests);
                    if (id.StartsWith("file-", StringComparison.Ordinal))
                    {
                        Interlocked.Increment(ref _fileMetadataRequests);
                    }

                    if (_folders.TryGetValue(id, out var folder))
                    {
                        var parentsJson = string.Join(',', folder.Parents.Select(static p => $"\"{p}\""));
                        var json = $"{{\"id\":\"{id}\",\"name\":\"{folder.Name}\",\"mimeType\":\"{folder.MimeType}\",\"parents\":[{parentsJson}]}}";
                        return JsonResponse(json);
                    }
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }

        private void UpdatePeak(int value)
        {
            int current;
            while ((current = Volatile.Read(ref _peak)) < value)
            {
                if (Interlocked.CompareExchange(ref _peak, value, current) == current)
                {
                    break;
                }
            }
        }

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
    }
}
