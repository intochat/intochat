using IntoChat.Memory;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Memory.Tests.Unit;

public sealed class Wave3DurableHybridMemoryFacts
{
    [Fact]
    public async Task DurableHybridMemoryRetainsItemsAndDeletesAcrossRestart_M8()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-mem-m8-{Guid.NewGuid():N}");
        var now = TimeProvider.System.GetUtcNow();
        var options = Options.Create(new MemoryOptions { StorageDirectory = tempDir });

        try
        {
            var store1 = new HybridVectorMemoryStore(embedder: new DeterministicMemoryEmbedder(), options: options);
            var ids = new[] { "m8-1", "m8-2", "m8-3", "m8-4", "m8-5" };
            for (var i = 0; i < ids.Length; i++)
            {
                _ = await store1.UpsertAsync(new MemoryItem(
                    ids[i], "alice", "owner", MemoryKind.Fact,
                    $"Topic {i}", $"Durable content for item {i}", $"cid-{i}", 7, now), ct);
            }

            var store2 = new HybridVectorMemoryStore(embedder: new DeterministicMemoryEmbedder(), options: options);
            var retained = 0;
            foreach (var id in ids)
            {
                if (await store2.GetAsync("alice", id, ["owner"], ct) is not null) { retained++; }
            }

            Assert.Equal(1.00, (double)retained / ids.Length);

            Assert.True(await store2.DeleteAsync("alice", "m8-3", ct));
            var store3 = new HybridVectorMemoryStore(embedder: new DeterministicMemoryEmbedder(), options: options);
            Assert.Null(await store3.GetAsync("alice", "m8-3", ["owner"], ct));
            Assert.NotNull(await store3.GetAsync("alice", "m8-1", ["owner"], ct));
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public async Task HybridMemoryMeetsM7RecallMrrGroundingAndScopeIsolation()
    {
        var ct = TestContext.Current.CancellationToken;
        var embedder = new DeterministicMemoryEmbedder();
        var options = Options.Create(new MemoryOptions { RequireVerbatimGrounding = true });
        var store = new HybridVectorMemoryStore(embedder: embedder, options: options);
        var now = TimeProvider.System.GetUtcNow();

        await AssertGroundingGateAsync(store, now, ct);
        var queries = await SeedCorpusAsync(store, now, ct);
        var (recallAt5, mrrAt10) = await EvaluateRankingAsync(store, embedder, queries, ct);

        Assert.True(recallAt5 >= 0.90, $"Expected Recall@5 >= 0.90, got {recallAt5:F3}");
        Assert.True(mrrAt10 >= 0.85, $"Expected MRR@10 >= 0.85, got {mrrAt10:F3}");

        var leakHits = await store.SearchAsync(new MemorySearchQuery(
            "alice", "FastCDC snapshot", ["memory/bots/unauthorized"], await embedder.EmbedAsync("FastCDC snapshot", ct), Limit: 10), ct);
        Assert.Empty(leakHits);
    }

    private static async Task AssertGroundingGateAsync(HybridVectorMemoryStore store, DateTimeOffset now, CancellationToken ct)
    {
        var guardedKinds = new[] { MemoryKind.Fact, MemoryKind.Decision, MemoryKind.Commitment };
        var rejected = 0;
        foreach (var kind in guardedKinds)
        {
            var ungrounded = new MemoryItem($"ug-{kind}", "alice", "owner", kind, "Ungrounded", "No cid", null, 5, now);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.UpsertAsync(ungrounded, ct));
            rejected++;
        }

        Assert.Equal(1.00, (double)rejected / guardedKinds.Length);
    }

    private static async Task<(string Query, string ExpectedId)[]> SeedCorpusAsync(
        HybridVectorMemoryStore store, DateTimeOffset now, CancellationToken ct)
    {
        var items = new (string Id, MemoryKind Kind, string Title, string Content, string Cid, string Query)[]
        {
            ("q1", MemoryKind.Decision, "FastCDC Snapshot", "Use FastCDC snapshot persistence for sovereign memory", "cid-1", "FastCDC snapshot"),
            ("q2", MemoryKind.Fact, "Orleans Grain", "Orleans grain state uses IPersistentState storage", "cid-2", "Orleans grain state"),
            ("q3", MemoryKind.Commitment, "Release Gate", "Ship Wave 3 memory gate before Friday", "cid-3", "Wave 3 memory gate"),
            ("q4", MemoryKind.Fact, "Relate Graph", "Relate graph stores Zettelkasten edges [[FastCDC Snapshot]]", "cid-1", "Relate graph Zettelkasten"),
            ("q5", MemoryKind.Decision, "AOT Codec", "Source generated JSON context keeps Native AOT clean", "cid-5", "Native AOT JSON context"),
        };

        foreach (var item in items)
        {
            _ = await store.UpsertAsync(new MemoryItem(
                item.Id, "alice", "owner", item.Kind, item.Title, item.Content, item.Cid, 8, now), ct);
        }

        return items.Select(static i => (i.Query, i.Id)).ToArray();
    }

    private static async Task<(double RecallAt5, double MrrAt10)> EvaluateRankingAsync(
        HybridVectorMemoryStore store,
        DeterministicMemoryEmbedder embedder,
        (string Query, string ExpectedId)[] queries,
        CancellationToken ct)
    {
        var recallHits = 0;
        var mrrSum = 0.0;
        foreach (var (query, expectedId) in queries)
        {
            var qVec = await embedder.EmbedAsync(query, ct);
            var results = await store.SearchAsync(new MemorySearchQuery("alice", query, ["owner"], qVec, Limit: 10), ct);
            var index = Array.FindIndex(results, r => string.Equals(r.Item.Id, expectedId, StringComparison.Ordinal));
            if (index >= 0 && index < 5) { recallHits++; }
            if (index >= 0) { mrrSum += 1.0 / (index + 1); }
        }

        return ((double)recallHits / queries.Length, mrrSum / queries.Length);
    }
}
