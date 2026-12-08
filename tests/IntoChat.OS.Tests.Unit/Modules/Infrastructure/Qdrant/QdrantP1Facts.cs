using System.Net;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.Infrastructure.Qdrant;

public sealed class QdrantP1Facts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void QdrantModule_IsDiscoveredByOperatingSystemModules_AndRegistersStoreAndContract()
    {
        Assert.Contains(OperatingSystemModules.Modules, static m => string.Equals(m.Id.Value, QdrantModule.ManifestName, StringComparison.Ordinal));

        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Qdrant:Endpoint"] = "http://localhost:6333",
            })
            .Build();
        services.AddSingleton<IConfiguration>(config);
        QdrantModule.ConfigureServices(services, config);

        using var sp = services.BuildServiceProvider();
        var store = sp.GetRequiredService<QdrantStore>();
        var qdrant = sp.GetRequiredService<IQdrant>();
        Assert.Same(store, qdrant);
        Assert.True(store.IsRemoteConfigured);
    }

    [Fact]
    public async Task QdrantNeuron_EnforcesSameBrainIsolation_AndPinsSearchBrainFilter()
    {
        var alice = new BrainId("alice");
        var bob = new BrainId("bob");
        var store = new QdrantStore();
        Assert.False(store.IsRemoteConfigured);

        var services = new ServiceCollection()
            .AddSingleton(store)
            .AddSingleton<IQdrant>(store)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = alice;
            o.Services = services;
        });
        os.Register<QdrantNeuron>();

        var vector = HybridMemoryEmbedder.LocalDeterministicEmbed("qdrant architecture review");
        var alicePoint = new QdrantPoint(Guid.NewGuid(), vector, new Dictionary<string, string> { ["brainId"] = "alice", ["title"] = "Alice Note" });
        var bobPoint = new QdrantPoint(Guid.NewGuid(), vector, new Dictionary<string, string> { ["brainId"] = "bob", ["title"] = "Bob Secret" });

        // Alice stores her own point; Bob stores his own point in his own brain.
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("alice", "alice", alice), Standing.Owner)))
        {
            var q = os.Get<IQdrant>(new NeuronId(alice, IQdrant.TypeName, IQdrant.DefaultKey));
            await q.EnsureCollectionAsync("memories", vector.Length, Ct);
            await q.UpsertAsync("memories", [alicePoint], Ct);
        }

        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("bob", "bob", bob), Standing.Owner)))
        {
            var q = os.Get<IQdrant>(new NeuronId(bob, IQdrant.TypeName, IQdrant.DefaultKey));
            await q.UpsertAsync("memories", [bobPoint], Ct);
        }

        // Alice searches even while trying to specify BrainId = "bob" -> pinned to "alice".
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("alice", "alice", alice), Standing.Owner)))
        {
            var q = os.Get<IQdrant>(new NeuronId(alice, IQdrant.TypeName, IQdrant.DefaultKey));
            var hits = await q.SearchAsync("memories", vector, new QdrantFilter(BrainId: "bob"), limit: 10, ct: Ct);
            var only = Assert.Single(hits);
            Assert.Equal("alice", only.Payload["brainId"]);
            Assert.Equal("Alice Note", only.Payload["title"]);

            // Cross-brain call to Bob's QdrantNeuron is refused.
            var bobNeuron = os.Get<IQdrant>(new NeuronId(bob, IQdrant.TypeName, IQdrant.DefaultKey));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bobNeuron.SearchAsync("memories", vector, ct: Ct));
        }
    }

    [Fact]
    public async Task LocalHybridVectorMemoryIndex_EmbedsOnUpsert_AndFusesDenseAndLexicalScoring()
    {
        var embedder = new HybridMemoryEmbedder();
        var index = new LocalHybridVectorMemoryIndex(rootDirectory: null, embedder);

        await index.UpsertAsync(
            "owner",
            IVectorMemoryIndex.EpisodicSummariesCollection,
            new VectorMemoryDocument(
                Id: "m-1",
                Kind: "meeting",
                Title: "Repository Deleting Policy",
                Text: "Discussed safely deleting unused repositories during release cleanup.",
                OccurredAt: DateTimeOffset.UtcNow.AddMonths(-2)),
            Ct);

        await index.UpsertAsync(
            "owner",
            IVectorMemoryIndex.EpisodicSummariesCollection,
            new VectorMemoryDocument(
                Id: "m-2",
                Kind: "meeting",
                Title: "Lunch Menu",
                Text: "Ordered sushi and green tea for Friday lunch.",
                OccurredAt: DateTimeOffset.UtcNow),
            Ct);

        // Query uses stem/morphological variants ("delete", "repository") that still match strongly via dense+lexical fusion.
        var hits = await index.SearchAsync("owner", new PersonalMemorySearchRequest("delete repository", Limit: 5), Ct);
        Assert.NotEmpty(hits);
        Assert.Equal("m-1", hits[0].Id);
        Assert.True(hits[0].Score > LocalHybridVectorMemoryIndex.MinHybridScore);
        Assert.DoesNotContain(hits, static h => h.Id == "m-2");
    }

    [Fact]
    public async Task QdrantHybridVectorMemoryIndex_UpsertsAndSearchesRemote_AndFallsBackGracefullyOnHttpFailure()
    {
        var embedder = new HybridMemoryEmbedder();
        var fallback = new LocalHybridVectorMemoryIndex(rootDirectory: null, embedder);
        var remoteStore = new QdrantStore();

        var hybrid = new QdrantHybridVectorMemoryIndex(
            fallback,
            embedder,
            remoteStore,
            configuration: null,
            logger: null,
            isRemoteConfigured: true);

        var doc = new VectorMemoryDocument(
            Id: "rec-42",
            Kind: "recording",
            Title: "Qdrant Sync",
            Text: "Elena confirmed Qdrant vector search works alongside RelateDB.",
            OccurredAt: DateTimeOffset.UtcNow.AddMonths(-3),
            Participants: ["Elena", "Vlad"]);

        await hybrid.UpsertAsync("owner", IVectorMemoryIndex.EpisodicSummariesCollection, doc, Ct);

        // Point was written to Qdrant with deterministic GUID and brainId payload.
        var scrolled = await remoteStore.ScrollAsync(IVectorMemoryIndex.EpisodicSummariesCollection, ct: Ct);
        var pt = Assert.Single(scrolled);
        Assert.Equal(QdrantHybridVectorMemoryIndex.DeterministicPointId("owner", IVectorMemoryIndex.EpisodicSummariesCollection, "rec-42"), pt.Id);
        Assert.Equal("owner", pt.Payload["brainId"]);

        // Remote hybrid search returns fused score with metadata.
        var hits = await hybrid.SearchAsync("owner", new PersonalMemorySearchRequest("Elena Qdrant", Person: "Elena", Limit: 5), Ct);
        var hit = Assert.Single(hits);
        Assert.Equal("rec-42", hit.Id);
        Assert.Equal("Qdrant Sync", hit.Title);
        Assert.True(hit.Score > 0.3);

        // Now simulate remote Qdrant HTTP outage -> graceful fallback to LocalHybridVectorMemoryIndex succeeds!
        var failingHttp = new HttpClient(new AlwaysFailHttpHandler()) { BaseAddress = new Uri("http://localhost:6333") };
        var brokenStore = new QdrantStore(httpClient: failingHttp);
        Assert.True(brokenStore.IsRemoteConfigured);

        var resilient = new QdrantHybridVectorMemoryIndex(
            fallback,
            embedder,
            brokenStore,
            configuration: null,
            logger: null,
            isRemoteConfigured: true);

        var fallbackHits = await resilient.SearchAsync("owner", new PersonalMemorySearchRequest("Elena Qdrant", Limit: 5), Ct);
        var fallbackHit = Assert.Single(fallbackHits);
        Assert.Equal("rec-42", fallbackHit.Id);
    }

    [Fact]
    public async Task QdrantStore_RemoteHttp_CallsExpectedRestEndpoints()
    {
        var handler = new FakeQdrantHttpHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://qdrant.local:6333") };
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Qdrant:Endpoint"] = "http://qdrant.local:6333",
                ["Qdrant:ApiKey"] = "secret-key",
            })
            .Build();

        var store = new QdrantStore(config, http);
        Assert.True(store.IsRemoteConfigured);

        var id = Guid.NewGuid();
        await store.EnsureCollectionAsync("brain_episodic_summaries", 3, Ct);
        await store.UpsertAsync("brain_episodic_summaries", [new QdrantPoint(id, [1f, 0f, 0f], new Dictionary<string, string> { ["brainId"] = "owner", ["title"] = "Test" })], Ct);
        var hits = await store.SearchAsync("brain_episodic_summaries", [1f, 0f, 0f], new QdrantFilter(BrainId: "owner"), limit: 5, ct: Ct);

        Assert.Single(hits);
        Assert.Equal("Test", hits[0].Payload["title"]);
        Assert.Contains(handler.Paths, static p => p.EndsWith("/collections/brain_episodic_summaries", StringComparison.Ordinal));
        Assert.Contains(handler.Paths, static p => p.EndsWith("/collections/brain_episodic_summaries/points?wait=true", StringComparison.Ordinal));
        Assert.Contains(handler.Paths, static p => p.EndsWith("/collections/brain_episodic_summaries/points/search", StringComparison.Ordinal));
    }

    [Fact]
    public async Task QdrantStore_RemoteHttp404_OnSearchAndScroll_ReturnsEmptyWithoutThrowing()
    {
        using var http = new HttpClient(new AlwaysNotFoundHttpHandler()) { BaseAddress = new Uri("http://qdrant.local:6333") };
        var store = new QdrantStore(httpClient: http);
        Assert.True(store.IsRemoteConfigured);

        var searchHits = await store.SearchAsync("brain_transcript_chunks", [1f, 0f, 0f], new QdrantFilter(BrainId: "owner"), limit: 5, ct: Ct);
        var scrolledPoints = await store.ScrollAsync("brain_transcript_chunks", limit: 16, ct: Ct);

        Assert.Empty(searchHits);
        Assert.Empty(scrolledPoints);
    }

    [Fact]
    public async Task QdrantHybridVectorMemoryIndex_PartialCollection404_PreservesHitsFromExistingCollection()
    {
        var embedder = new HybridMemoryEmbedder();
        var fallback = new LocalHybridVectorMemoryIndex(rootDirectory: null, embedder);
        var handler = new PartialCollectionHttpHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://qdrant.local:6333") };
        var store = new QdrantStore(httpClient: http);

        var hybrid = new QdrantHybridVectorMemoryIndex(
            fallback,
            embedder,
            store,
            configuration: null,
            logger: null,
            isRemoteConfigured: true);

        var hits = await hybrid.SearchAsync("owner", new PersonalMemorySearchRequest("Qdrant roadmap", Limit: 5), Ct);

        var only = Assert.Single(hits);
        Assert.Equal("ep-1", only.Id);
        Assert.Equal(IVectorMemoryIndex.EpisodicSummariesCollection, only.Collection);
        Assert.Equal("Qdrant Roadmap", only.Title);
    }

    [Fact]
    public async Task QdrantHybridVectorMemoryIndex_Search_EnsuresEachCollectionOnceBeforeSearching()
    {
        var embedder = new HybridMemoryEmbedder();
        var fallback = new LocalHybridVectorMemoryIndex(rootDirectory: null, embedder);
        var recordingQdrant = new RecordingQdrant();

        var hybrid = new QdrantHybridVectorMemoryIndex(
            fallback,
            embedder,
            recordingQdrant,
            configuration: null,
            logger: null,
            isRemoteConfigured: true);

        await hybrid.SearchAsync("owner", new PersonalMemorySearchRequest("quarterly plan", Limit: 5), Ct);
        await hybrid.SearchAsync("owner", new PersonalMemorySearchRequest("quarterly plan follow up", Limit: 5), Ct);

        var expectedDim = (await embedder.EmbedAsync("quarterly plan", Ct)).Length;
        Assert.Equal(1, recordingQdrant.EnsureCalls.Count(c => c.Collection == IVectorMemoryIndex.EpisodicSummariesCollection && c.VectorSize == expectedDim));
        Assert.Equal(1, recordingQdrant.EnsureCalls.Count(c => c.Collection == IVectorMemoryIndex.TranscriptChunksCollection && c.VectorSize == expectedDim));

        var firstEnsureEpisodic = recordingQdrant.CallOrder.IndexOf($"ensure:{IVectorMemoryIndex.EpisodicSummariesCollection}");
        var firstSearchEpisodic = recordingQdrant.CallOrder.IndexOf($"search:{IVectorMemoryIndex.EpisodicSummariesCollection}");
        var firstEnsureTranscripts = recordingQdrant.CallOrder.IndexOf($"ensure:{IVectorMemoryIndex.TranscriptChunksCollection}");
        var firstSearchTranscripts = recordingQdrant.CallOrder.IndexOf($"search:{IVectorMemoryIndex.TranscriptChunksCollection}");

        Assert.True(firstEnsureEpisodic >= 0 && firstEnsureEpisodic < firstSearchEpisodic);
        Assert.True(firstEnsureTranscripts >= 0 && firstEnsureTranscripts < firstSearchTranscripts);
    }

    [Fact]
    public async Task QdrantHybridVectorMemoryIndex_Routes1536DimSemanticVectorsToV2CollectionsWithoutBreaking384DimCollections()
    {
        var semanticEmbedder = new FixedDimensionEmbedder(1536);
        var fallback = new LocalHybridVectorMemoryIndex(rootDirectory: null, semanticEmbedder);
        var recordingQdrant = new RecordingQdrant();
        var hybrid = new QdrantHybridVectorMemoryIndex(
            fallback,
            semanticEmbedder,
            recordingQdrant,
            configuration: null,
            logger: null,
            isRemoteConfigured: true);

        var doc = new VectorMemoryDocument("ep-1536", "episode", "Foundry Embeddings", "Semantic 1536d embedding test", DateTimeOffset.UtcNow);
        await hybrid.UpsertAsync("try-claimed-brain", IVectorMemoryIndex.EpisodicSummariesCollection, doc, Ct);
        await hybrid.SearchAsync("try-claimed-brain", new PersonalMemorySearchRequest("Foundry Embeddings", Limit: 5), Ct);

        Assert.Contains(recordingQdrant.EnsureCalls, static c => c.Collection == "brain_episodic_summaries_v2_1536" && c.VectorSize == 1536);
        Assert.Contains(recordingQdrant.EnsureCalls, static c => c.Collection == "brain_transcript_chunks_v2_1536" && c.VectorSize == 1536);
        Assert.DoesNotContain(recordingQdrant.EnsureCalls, static c => c.Collection == "brain_episodic_summaries" && c.VectorSize == 1536);
    }

    private sealed class FixedDimensionEmbedder(int dimension) : IMemoryEmbedder
    {
        public Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
        {
            var vec = new float[dimension];
            vec[0] = 1f;
            return Task.FromResult(vec);
        }
    }

    [Fact]
    public async Task QdrantHybridVectorMemoryIndex_EmptyQdrantSearch_FallsBackToLocalHits()
    {
        var embedder = new HybridMemoryEmbedder();
        var fallback = new LocalHybridVectorMemoryIndex(rootDirectory: null, embedder);
        await fallback.UpsertAsync(
            "owner",
            IVectorMemoryIndex.EpisodicSummariesCollection,
            new VectorMemoryDocument(
                Id: "legacy-jsonl-1",
                Kind: "meeting",
                Title: "Pre-Qdrant Migration Notes",
                Text: "Legacy JSONL memory entry recorded before Qdrant was enabled.",
                OccurredAt: DateTimeOffset.UtcNow.AddMonths(-1)),
            Ct);

        var emptyRemote = new RecordingQdrant();
        var hybrid = new QdrantHybridVectorMemoryIndex(
            fallback,
            embedder,
            emptyRemote,
            configuration: null,
            logger: null,
            isRemoteConfigured: true);

        var hits = await hybrid.SearchAsync("owner", new PersonalMemorySearchRequest("Pre-Qdrant Migration", Limit: 5), Ct);

        var only = Assert.Single(hits);
        Assert.Equal("legacy-jsonl-1", only.Id);
        Assert.Equal("Pre-Qdrant Migration Notes", only.Title);
    }

    [Fact]
    public async Task AIModule_UsesIntoChatOSHomeKey_ForLocalVectorFallbackPersistence()
    {
        var tempHome = Path.Combine(Path.GetTempPath(), $"intochat-vectors-home-{Guid.NewGuid():N}");
        try
        {
            var services = new ServiceCollection();
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [IntoChatOSNames.HomeKey] = tempHome,
                })
                .Build();
            services.AddSingleton<IConfiguration>(config);
            AIModule.ConfigureServices(services, config);

            using var sp = services.BuildServiceProvider();
            var localIndex = sp.GetRequiredService<LocalHybridVectorMemoryIndex>();
            await localIndex.UpsertAsync(
                "alice",
                IVectorMemoryIndex.EpisodicSummariesCollection,
                new VectorMemoryDocument("doc-1", "meeting", "Cloud Home", "Persisted under IntoChatOS:Home.", DateTimeOffset.UtcNow),
                Ct);

            var expectedPath = Path.Combine(tempHome, "vectors", "alice", "vectors.jsonl");
            Assert.True(File.Exists(expectedPath), $"Expected vectors.jsonl under IntoChatOS:Home at '{expectedPath}'.");
        }
        finally
        {
            if (Directory.Exists(tempHome))
            {
                Directory.Delete(tempHome, recursive: true);
            }
        }
    }

    private sealed class AlwaysFailHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("Simulated Qdrant outage");
    }

    private sealed class AlwaysNotFoundHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("""{"status":{"error":"Not found: Collection doesn't exist"}}""", Encoding.UTF8, "application/json"),
            });
    }

    private sealed class PartialCollectionHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post && path.EndsWith($"/collections/{IVectorMemoryIndex.TranscriptChunksCollection}/points/search", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            if (request.Method == HttpMethod.Post && path.EndsWith($"/collections/{IVectorMemoryIndex.EpisodicSummariesCollection}/points/search", StringComparison.Ordinal))
            {
                var json = JsonSerializer.Serialize(new
                {
                    result = new[]
                    {
                        new
                        {
                            id = Guid.NewGuid().ToString("D"),
                            score = 0.88f,
                            payload = new Dictionary<string, string>
                            {
                                ["brainId"] = "owner",
                                ["docId"] = "ep-1",
                                ["kind"] = "meeting",
                                ["title"] = "Qdrant Roadmap",
                                ["text"] = "Agreed on Qdrant hybrid memory milestones.",
                            },
                        },
                    },
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"status":"ok"}""", Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class RecordingQdrant : IQdrant
    {
        public List<(string Collection, int VectorSize)> EnsureCalls { get; } = [];
        public List<string> CallOrder { get; } = [];

        public Task EnsureCollectionAsync(string collection, int vectorSize, CancellationToken ct = default)
        {
            EnsureCalls.Add((collection, vectorSize));
            CallOrder.Add($"ensure:{collection}");
            return Task.CompletedTask;
        }

        public Task UpsertAsync(string collection, QdrantPoint[] points, CancellationToken ct = default)
        {
            CallOrder.Add($"upsert:{collection}");
            return Task.CompletedTask;
        }

        public Task<QdrantHit[]> SearchAsync(string collection, float[] vector, QdrantFilter? filter = null, int limit = 10, CancellationToken ct = default)
        {
            CallOrder.Add($"search:{collection}");
            return Task.FromResult(Array.Empty<QdrantHit>());
        }

        public Task<QdrantPoint[]> ScrollAsync(string collection, int limit = 256, CancellationToken ct = default, QdrantFilter? filter = null)
        {
            _ = filter;
            CallOrder.Add($"scroll:{collection}");
            return Task.FromResult(Array.Empty<QdrantPoint>());
        }
    }

    private sealed class FakeQdrantHttpHandler : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri!.PathAndQuery);
            if (request.Method == HttpMethod.Get && request.RequestUri.AbsolutePath.EndsWith("/collections/brain_episodic_summaries", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            if (request.Method == HttpMethod.Post && request.RequestUri.AbsolutePath.EndsWith("/points/search", StringComparison.Ordinal))
            {
                var json = JsonSerializer.Serialize(new
                {
                    result = new[]
                    {
                        new
                        {
                            id = Guid.NewGuid().ToString("D"),
                            score = 0.91f,
                            payload = new Dictionary<string, string> { ["brainId"] = "owner", ["title"] = "Test" },
                        },
                    },
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"status":"ok"}""", Encoding.UTF8, "application/json"),
            });
        }
    }
}
