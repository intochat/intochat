using DigitalBrain;
using IntoChat.Capabilities.Cas;
using IntoChat.Memory;
using IntoChat.Modules.AI.Memory;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Memory.Tests.Unit;

public sealed class Wave5MemoryLayerFacts
{
    private static readonly NeuronId MainId = new(new BrainId("alice"), IBrainMemory.NeuronType, IBrainMemory.DefaultKey);

    [Fact]
    public async Task AllTenMemoryKindsRoundTripThroughBrainMemoryNeuron()
    {
        var ct = TestContext.Current.CancellationToken;
        var neuron = CreateNeuron(out _, out _);
        var kinds = new[]
        {
            "fact", "preference", "rule", "decision", "commitment",
            "episode", "state", "howto", "idea", "question",
        };

        foreach (var kind in kinds)
        {
            var id = await neuron.RememberFactOrRule($"Subject-{kind}", $"Content for {kind}", kind: kind, ct: ct);
            var detail = await neuron.ReadMemoryDetail(id, ct);
            Assert.NotNull(detail);
            Assert.Equal(kind, detail.Kind);
        }

        Assert.Equal(10, Enum.GetValues<MemoryKind>().Length);
    }

    [Fact]
    public async Task HybridVectorStoreRecallsByPure384DCosineSimilarity()
    {
        var ct = TestContext.Current.CancellationToken;
        var embedder = new DeterministicMemoryEmbedder();
        var store = new HybridVectorMemoryStore(embedder: embedder);
        var vec = await embedder.EmbedAsync("Quantum cryptography lattice key exchange", ct);

        _ = await store.UpsertAsync(new MemoryItem(
            "vec-1", "alice", "owner", MemoryKind.Fact,
            "Lattice Crypto", "Quantum cryptography lattice key exchange",
            null, 8, TimeProvider.System.GetUtcNow(), vec), ct);

        var hits = await store.SearchAsync(new MemorySearchQuery(
            BrainId: "alice",
            Text: string.Empty,
            AllowedScopes: [],
            QueryEmbedding: vec,
            Limit: 4), ct);

        var hit = Assert.Single(hits);
        Assert.Equal("vec-1", hit.Item.Id);
        Assert.True(hit.Score >= 0.99);
    }

    [Fact]
    public async Task LatticeAuthorizerEnforcesStrictCrossScopeIsolation()
    {
        var ct = TestContext.Current.CancellationToken;
        var authorizer = new LatticeMemoryScopeAuthorizer();
        var store = new HybridVectorMemoryStore();
        var now = TimeProvider.System.GetUtcNow();

        _ = await store.UpsertAsync(new MemoryItem("b-alpha", "alice", "memory/bots/alpha", MemoryKind.Fact, "Alpha", "Alpha secret", null, 7, now), ct);
        _ = await store.UpsertAsync(new MemoryItem("b-beta", "alice", "memory/bots/beta", MemoryKind.Fact, "Beta", "Beta secret", null, 7, now), ct);
        _ = await store.UpsertAsync(new MemoryItem("a-grid", "alice", "memory/apps/gridcraft", MemoryKind.Fact, "Grid", "GridCraft data", null, 7, now), ct);
        _ = await store.UpsertAsync(new MemoryItem("a-photo", "alice", "memory/apps/photocraft", MemoryKind.Fact, "Photo", "PhotoCraft data", null, 7, now), ct);

        var alphaAccess = await authorizer.AuthorizeReadAsync("alice", "memory/bots/alpha", null, ct);
        Assert.NotNull(await store.GetAsync("alice", "b-alpha", alphaAccess.AllowedScopes, ct));
        Assert.Null(await store.GetAsync("alice", "b-beta", alphaAccess.AllowedScopes, ct));

        var gridAccess = await authorizer.AuthorizeReadAsync("alice", "memory/apps/gridcraft", null, ct);
        Assert.NotNull(await store.GetAsync("alice", "a-grid", gridAccess.AllowedScopes, ct));
        Assert.Null(await store.GetAsync("alice", "a-photo", gridAccess.AllowedScopes, ct));
        Assert.DoesNotContain("owner", gridAccess.AllowedScopes, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ThreeRungRecallUsesFastCdcCasForVerbatimTranscript()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = Options.Create(new MemoryOptions { MaxTurnSummaryLength = 40 });
        var neuron = CreateNeuron(out _, out var cas, options);

        var longReply = "We decided to deploy the new FastCDC CAS transcript pipeline across all sovereign brains tomorrow morning.";
        await neuron.RecordSettledTurn("conv-1", "run-1", "coach", "What is the CAS plan?", longReply, ct: ct);
        _ = await neuron.RememberFactOrRule("CAS Pipeline", "FastCDC CAS transcript pipeline details", kind: "decision", ct: ct);

        var rung1 = await neuron.SearchMemory("FastCDC CAS transcript", limit: 4, ct: ct);
        Assert.NotEmpty(rung1);
        var turnHit = Assert.Single(rung1, static h => h.Id == "turn:conv-1:run-1");

        var rung2 = await neuron.ExpandMemoryNeighbors(turnHit.Id, limit: 4, ct: ct);
        Assert.NotEmpty(rung2);
        Assert.DoesNotContain(rung2, h => h.Id == turnHit.Id);

        var rung3 = await neuron.ReadMemoryTranscript(turnHit.Id, ct);
        Assert.NotNull(rung3);
        Assert.Contains(longReply, rung3, StringComparison.Ordinal);
        Assert.True(rung3.Length > turnHit.Snippet.Length);
        Assert.NotNull(cas);
    }

    [Fact]
    public async Task UpdateMemoryAndImportArchiveSupportIcsAndPlaud()
    {
        var ct = TestContext.Current.CancellationToken;
        var neuron = CreateNeuron(out _, out _);

        var id = await neuron.RememberFactOrRule("Old Title", "Old content", kind: "idea", importance: 3, ct: ct);
        Assert.True(await neuron.UpdateMemory(id, "New Title", "Updated architecture decision", kind: "decision", importance: 9, ct: ct));

        var detail = await neuron.ReadMemoryDetail(id, ct);
        Assert.NotNull(detail);
        Assert.Equal("decision", detail.Kind);
        Assert.Equal("New Title", detail.Title);
        Assert.Equal("Updated architecture decision", detail.Body);

        const string ics = """
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            SUMMARY:Design Sync
            DESCRIPTION:Review Wave 5 memory lattice
            END:VEVENT
            END:VCALENDAR
            """;
        Assert.Equal(1, await neuron.ImportMemoryArchive("ics", ics, ct: ct));

        const string plaud = "# Standup Notes\nAlice and Bob aligned on 3-rung recall.";
        Assert.Equal(1, await neuron.ImportMemoryArchive("plaud", plaud, ct: ct));

        var hits = await neuron.SearchMemory("Design Sync", ct: ct);
        Assert.Contains(hits, static h => h.Title == "Design Sync");

        var plaudHits = await neuron.SearchMemory("Standup Notes", ct: ct);
        Assert.Contains(plaudHits, static h => h.Title == "Standup Notes");
    }

    private static BrainMemoryNeuron CreateNeuron(
        out HybridVectorMemoryStore store,
        out InMemoryFastCdcInformationStore cas,
        IOptions<MemoryOptions>? options = null)
    {
        var embedder = new DeterministicMemoryEmbedder();
        store = new HybridVectorMemoryStore(embedder: embedder);
        cas = new InMemoryFastCdcInformationStore();
        return new BrainMemoryNeuron(
            MainId,
            store,
            embedder,
            new LatticeMemoryScopeAuthorizer(),
            options,
            TimeProvider.System,
            cas);
    }
}
