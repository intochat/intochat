using System.Net;
using DigitalBrain;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Infrastructure.Storage;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.OS.Tests.Unit.Modules.Infrastructure.Storage;

public sealed class ChallengerStorageConcurrencyFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "ic-challenger-store-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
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
    public async Task SqliteMembershipTable_FailedUpdateWithStaleRowEtagDoesNotMutateTableVersion()
    {
        using var store = new SqliteBrainStateStore(CreateDiskHome(), CreateTestCustody());
        var table = new SqliteMembershipTable(store);
        await table.InitializeMembershipTable(true);
        var addr = SiloAddress.New(IPAddress.Loopback, 11111, 1);
        var entry = new MembershipEntry
        {
            SiloAddress = addr,
            Status = SiloStatus.Active,
            HostName = "localhost",
            SiloName = "silo-1",
            StartTime = DateTime.UtcNow,
            IAmAliveTime = DateTime.UtcNow,
        };
        var initial = await table.ReadAll();
        Assert.True(await table.InsertRow(entry, initial.Version.Next()));

        var afterInsert = await table.ReadAll();
        var rejected = await table.UpdateRow(entry, "wrong-row-etag", afterInsert.Version.Next());
        Assert.False(rejected);

        var afterRejection = await table.ReadAll();
        Assert.Equal(afterInsert.Version.Version, afterRejection.Version.Version);
        Assert.Equal(afterInsert.Version.VersionEtag, afterRejection.Version.VersionEtag);
    }

    [Fact]
    public async Task SqliteBrainGraphStore_KHopTerminatesOnSelfLoopAndCycles()
    {
        using var store = new SqliteBrainGraphStore(CreateDiskHome());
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

        Assert.Equal(3, edges.Count);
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
