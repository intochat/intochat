using IntoChat.OS.Modules.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Decentralized;

public sealed class StageBRuntimeFacts
{
    [Fact]
    public async Task AtomicSqliteNeuronStore_CommitsAllFourTablesAtomicallyInWalMode()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"stageb-wal-{Guid.NewGuid():N}.db");
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var store = new AtomicSqliteNeuronStore(dbPath);
            await store.InitializeAsync(ct);

            var journalMode = await store.GetJournalModeAsync(ct);
            Assert.Equal("wal", journalMode, ignoreCase: true);

            var request = new AtomicTurnCommitRequest(
                "neuron-alpha",
                [1, 2, 3, 4],
                1,
                [new AtomicOutboxEvent("evt-1", "brain.turn", [9, 8])],
                "mesh-sync",
                "cursor-42",
                new AtomicBrainCommitNode("commit-1", "root", "author-1", 1_700_000_000_000));

            await store.CommitTurnAsync(request, ct);

            var state = await store.ReadStateAsync("neuron-alpha", ct);
            var outbox = await store.ReadPendingOutboxAsync(ct);
            var cursor = await store.ReadSyncCursorAsync("mesh-sync", ct);
            var commitNode = await store.ReadCommitNodeAsync("commit-1", ct);

            Assert.NotNull(state);
            Assert.Equal(1, state.StateVersion);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, state.StatePayload);
            Assert.Single(outbox);
            Assert.Equal("evt-1", outbox[0].EventId);
            Assert.Equal("cursor-42", cursor);
            Assert.NotNull(commitNode);
            Assert.Equal("root", commitNode.ParentHash);
        }
        finally
        {
            CleanupSqliteFiles(dbPath);
        }
    }

    [Fact]
    public async Task AtomicSqliteNeuronStore_RollsBackAllTablesOnCommitNodeConflict()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"stageb-rollback-{Guid.NewGuid():N}.db");
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var store = new AtomicSqliteNeuronStore(dbPath);
            await store.InitializeAsync(ct);

            var initial = new AtomicTurnCommitRequest(
                "neuron-beta",
                [10],
                1,
                [new AtomicOutboxEvent("evt-init", "brain.turn", [1])],
                "mesh-sync",
                "cursor-1",
                new AtomicBrainCommitNode("dup-commit", "root", "author-1", 1_700_000_000_001));
            await store.CommitTurnAsync(initial, ct);

            var conflicting = new AtomicTurnCommitRequest(
                "neuron-beta",
                [99],
                2,
                [new AtomicOutboxEvent("evt-rolled-back", "brain.turn", [2])],
                "mesh-sync",
                "cursor-2",
                new AtomicBrainCommitNode("dup-commit", "dup-commit", "author-1", 1_700_000_000_002));

            await Assert.ThrowsAsync<SqliteException>(() => store.CommitTurnAsync(conflicting, ct));

            var state = await store.ReadStateAsync("neuron-beta", ct);
            var outbox = await store.ReadPendingOutboxAsync(ct);
            var cursor = await store.ReadSyncCursorAsync("mesh-sync", ct);

            Assert.NotNull(state);
            Assert.Equal(1, state.StateVersion);
            Assert.Single(outbox);
            Assert.Equal("evt-init", outbox[0].EventId);
            Assert.Equal("cursor-1", cursor);
        }
        finally
        {
            CleanupSqliteFiles(dbPath);
        }
    }

    private static void CleanupSqliteFiles(string dbPath)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = dbPath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
