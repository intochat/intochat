using System.Net;
using System.Numerics.Tensors;
using System.Text;
using System.Text.Json;
using IntoChat.Memory;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Memory.Tests.Unit;

public sealed class QdrantPointerIndexFacts
{
    [Fact]
    public async Task Upsert_SendsZeroPiiFields_AndOnlyPointerMetadata()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new RecordingQdrantHandler();
        using var http = new HttpClient(handler);
        var opts = Options.Create(new MemoryOptions { QdrantEndpoint = "http://qdrant.local:6333" });
        using var qdrant = new QdrantMemoryVectorIndex(opts, http);
        var store = new HybridVectorMemoryStore(options: opts, qdrantIndex: qdrant);

        var secretTitle = "Secret SSN Vault";
        var secretContent = "Alice SSN 123-45-6789 confidential medical record";
        var id = await store.UpsertAsync(new MemoryItem(
            "mem-pii-1", "brain-1", "owner", MemoryKind.Fact, secretTitle, secretContent, null, 9, DateTimeOffset.UtcNow, null), ct);

        Assert.Equal("mem-pii-1", id);
        Assert.NotEmpty(handler.UpsertBodies);
        var body = handler.UpsertBodies[^1];
        Assert.DoesNotContain(secretTitle, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("123-45-6789", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("confidential", body, StringComparison.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(body);
        var payload = doc.RootElement.GetProperty("points")[0].GetProperty("payload");
        var keys = payload.EnumerateObject().Select(static p => p.Name).OrderBy(static k => k, StringComparer.Ordinal).ToArray();
        Assert.Equal(["active", "brainId", "kind", "memoryId", "scopeId"], keys);
        Assert.Equal("mem-pii-1", payload.GetProperty("memoryId").GetString());
        Assert.True(payload.GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task SearchAndDelete_PropagateExactMemoryId_AndRemovePoint()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new RecordingQdrantHandler();
        using var http = new HttpClient(handler);
        var opts = Options.Create(new MemoryOptions { QdrantEndpoint = "http://qdrant.local:6333" });
        using var qdrant = new QdrantMemoryVectorIndex(opts, http);
        var store = new HybridVectorMemoryStore(options: opts, qdrantIndex: qdrant);

        var vec = DeterministicMemoryEmbedder.Embed("quantum architecture");
        _ = await store.UpsertAsync(new MemoryItem(
            "mem-ann-1", "brain-1", "owner", MemoryKind.Decision, "Architecture", "Quantum mesh topology", null, 8, DateTimeOffset.UtcNow, vec), ct);

        handler.NextSearchHits = [("mem-ann-1", 0.96)];
        var results = await store.SearchAsync(new MemorySearchQuery("brain-1", "", ["owner"], vec, null, null, null, 5), ct);
        Assert.Single(results);
        Assert.Equal("mem-ann-1", results[0].Item.Id);
        Assert.True(results[0].Score >= 0.95);

        var deleted = await store.DeleteAsync("brain-1", "mem-ann-1", ct);
        Assert.True(deleted);
        Assert.Single(handler.DeleteBodies);
        Assert.Contains(QdrantMemoryVectorIndex.ToPointUuid("brain-1", "mem-ann-1"), handler.DeleteBodies[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task OfflineFallback_WorksWithoutThrowing_WhenQdrantIsUnreachable()
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient(new FailingHandler());
        var opts = Options.Create(new MemoryOptions { QdrantEndpoint = "http://qdrant.offline:6333" });
        using var qdrant = new QdrantMemoryVectorIndex(opts, http);
        var store = new HybridVectorMemoryStore(options: opts, qdrantIndex: qdrant);

        var vec = DeterministicMemoryEmbedder.Embed("offline resilience");
        _ = await store.UpsertAsync(new MemoryItem(
            "mem-off-1", "brain-1", "owner", MemoryKind.Fact, "Resilience", "Offline fallback works cleanly", null, 7, DateTimeOffset.UtcNow, vec), ct);

        var results = await store.SearchAsync(new MemorySearchQuery("brain-1", "offline fallback", ["owner"], vec, null, null, null, 5), ct);
        Assert.Single(results);
        Assert.Equal("mem-off-1", results[0].Item.Id);
    }

    [Fact]
    public async Task SemanticProcrustesEmbedder_ProjectsTo384UnitNorm_AndFallsBackOffline()
    {
        var ct = TestContext.Current.CancellationToken;
        var raw1536 = Enumerable.Range(0, 1536).Select(static i => MathF.Sin(i * 0.1f)).ToArray();
        using var okHttp = new HttpClient(new FakeEmbeddingHandler(raw1536));
        var okOpts = Options.Create(new MemoryOptions { EmbeddingEndpoint = "http://embed.local/v1", EmbeddingModel = "test-embed" });
        using var embedder = new SemanticProcrustesEmbedder(okOpts, okHttp);

        var projected = await embedder.EmbedAsync("semantic vector test", ct);
        Assert.Equal(384, projected.Length);
        Assert.InRange(TensorPrimitives.Norm(projected), 0.99f, 1.01f);

        using var failHttp = new HttpClient(new FailingHandler());
        using var fallbackEmbedder = new SemanticProcrustesEmbedder(okOpts, failHttp);
        var fallback = await fallbackEmbedder.EmbedAsync("semantic vector test", ct);
        Assert.Equal(384, fallback.Length);
        Assert.InRange(TensorPrimitives.Norm(fallback), 0.99f, 1.01f);
    }

    private sealed class RecordingQdrantHandler : HttpMessageHandler
    {
        public List<string> UpsertBodies { get; } = [];
        public List<string> DeleteBodies { get; } = [];
        public (string MemoryId, double Score)[] NextSearchHits { get; set; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);

            if (path.EndsWith("/points", StringComparison.Ordinal) && request.Method == HttpMethod.Put)
            {
                UpsertBodies.Add(body);
                return JsonOk("{\"status\":\"ok\"}");
            }

            if (path.EndsWith("/points/delete", StringComparison.Ordinal))
            {
                DeleteBodies.Add(body);
                return JsonOk("{\"status\":\"ok\"}");
            }

            if (path.EndsWith("/points/search", StringComparison.Ordinal))
            {
                var hits = NextSearchHits.Select(static h => new
                {
                    id = "00000000-0000-0000-0000-000000000001",
                    score = h.Score,
                    payload = new { memoryId = h.MemoryId, brainId = "brain-1", scopeId = "owner", kind = "Decision", active = true },
                });
                return JsonOk(JsonSerializer.Serialize(new { result = hits }));
            }

            return JsonOk("{\"status\":\"ok\"}");
        }

        private static HttpResponseMessage JsonOk(string json)
            => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private sealed class FakeEmbeddingHandler(float[] vector) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = JsonSerializer.Serialize(new { data = new[] { new { embedding = vector } } });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("Simulated offline endpoint");
    }
}
