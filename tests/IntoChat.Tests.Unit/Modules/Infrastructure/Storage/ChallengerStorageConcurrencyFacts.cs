using System.Text;
using DigitalBrain;
using IntoChat.Host.Custody;
using IntoChat.Host.Storage;
using IntoChat.Host.Strategies;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.State;
using Orleans.Storage;

namespace IntoChat.Tests.Unit.Modules.Infrastructure.Storage;

public sealed class ChallengerStorageConcurrencyFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "ic-challenger-store-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private SovereignHome CreateDiskHome()
        => new(SovereignPersistenceMode.InstalledMainOs, _tempRoot, IsInMemory: false, MasterKeyCustodyKind.Tpm);

    private static ConfiguredMasterKeyCustody CreateTestCustody()
        => new([.. Enumerable.Range(1, 32).Select(static i => (byte)i)]);

    [Fact]
    public async Task InMemoryBrainStateStore_FailedUpdateWithStaleEtagDoesNotMutateStoredPayload()
    {
        var store = new InMemoryBrainStateStore();
        var brain = new BrainId("challenger");
        var initialBytes = Encoding.UTF8.GetBytes("{\"revision\":1}");
        var stamp = await store.WriteRecordAsync(brain, "Default", "neuron/challenger/1", "state", initialBytes, "TestState", new BrainRecordStamp(false, 0, null), Ct);

        _ = await Assert.ThrowsAsync<InconsistentStateException>(() =>
            store.WriteRecordAsync(brain, "Default", "neuron/challenger/1", "state", Encoding.UTF8.GetBytes("{\"revision\":2}"), "TestState", new BrainRecordStamp(true, 1, "wrong-etag"), Ct).AsTask());

        var afterRejection = await store.ReadRecordAsync(brain, "Default", "neuron/challenger/1", "state", Ct);
        Assert.NotNull(afterRejection);
        Assert.Equal(stamp.ETag, afterRejection.Stamp.ETag);
        Assert.Equal(initialBytes, afterRejection.Bytes.ToArray());
    }

    [Fact]
    public async Task InMemoryBrainGraphStore_KHopTerminatesOnSelfLoopAndCycles()
    {
        var store = new InMemoryBrainGraphStore();
        var brain = new BrainId("cycle-brain");
        await store.UpsertGraphBatchAsync(
            brain,
            [],
            [
                new GraphEdgeRecord("A", "A", "SELF", 1.0f, 100),
                new GraphEdgeRecord("A", "B", "NEXT", 1.0f, 200),
                new GraphEdgeRecord("B", "C", "NEXT", 1.0f, 300),
                new GraphEdgeRecord("C", "A", "BACK", 1.0f, 400),
            ],
            Ct);

        var edges = await store.TraverseKHopAsync(brain, "A", maxHops: 8, maxRows: 50, Ct);

        Assert.Equal(4, edges.Count);
        Assert.Contains(edges, static e => e.FromNodeId == "A" && e.ToNodeId == "A");
        Assert.Contains(edges, static e => e.FromNodeId == "A" && e.ToNodeId == "B");
        Assert.Contains(edges, static e => e.FromNodeId == "B" && e.ToNodeId == "C");
    }

    [Fact]
    public async Task BrainSlabArena_RestartAfterWalRotationDoesNotPrematurelyRotateNextWrite()
    {
        var home = CreateDiskHome();
        var custody = CreateTestCustody();
        var brain = new BrainId("wal-restart");
        var vectors1 = new SlabBrainVectorStore(home, custody, warmTierThreshold: 100);
        var batch = Enumerable.Range(0, 260)
            .Select(i => new VectorCompassEntry($"e{i}", "note", $"Title {i}", $"Body {i}", [1f, i * 0.01f], 1000 + i))
            .ToArray();
        await vectors1.UpsertBatchAsync(brain, "episodic", batch, Ct);
        Assert.True(File.Exists(home.BrainVectorWalPath(brain.Value) + ".000001"));

        var vectors2 = new SlabBrainVectorStore(home, custody, warmTierThreshold: 100);
        await vectors2.UpsertBatchAsync(brain, "episodic", [new VectorCompassEntry("e260", "note", "Title 260", "Body 260", [1f, 2.6f], 2000)], Ct);

        Assert.False(File.Exists(home.BrainVectorWalPath(brain.Value) + ".000002"));
        var hits = await vectors2.SearchTopKAsync(brain, "episodic", new float[] { 1f, 2.6f }, "Title 260", null, 5, Ct);
        Assert.Contains(hits, static h => h.EntryId == "e260");
    }
}
