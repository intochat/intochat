using IntoChat.OS.Modules.Infrastructure.Storage;
using IntoChat.OS.Sandbox.Wasm;
using Microsoft.Data.Sqlite;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Decentralized;

public sealed class StageBRuntimeFacts
{
    private static readonly byte[] ValidWasmHeader = [0x00, 0x61, 0x73, 0x6D, 0x01, 0x00, 0x00, 0x00];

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

    [Fact]
    public void WasmSynapseSandboxRunner_RejectsInvalidMagicHeader()
    {
        var request = new WasmSynapseExecutionRequest(
            "bad-mod",
            new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x00, 0x00, 0x00 },
            "run",
            1_000);

        var result = WasmSynapseSandboxRunner.ExecuteGuarded(request, _ => 1d);

        Assert.False(result.Succeeded);
        Assert.Contains("magic", result.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WasmSynapseSandboxRunner_RejectsFuelExhaustion()
    {
        var request = new WasmSynapseExecutionRequest("fuel-mod", ValidWasmHeader, "run", 25);

        var result = WasmSynapseSandboxRunner.ExecuteGuarded(
            request,
            meter =>
            {
                meter.ConsumeOrThrow(20);
                return 42d;
            });

        Assert.False(result.Succeeded);
        Assert.Equal(WasmSynapseSandboxRunner.InstantiationFuelCost, result.FuelConsumed);
        Assert.Contains("Fuel exhausted", result.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WasmSynapseSandboxRunner_CanonicalizesFloat32AndFloat64NaN()
    {
        var signalingNan32 = BitConverter.Int32BitsToSingle(0x7F800001);
        var canonical32 = WasmSynapseSandboxRunner.CanonicalizeNanFloat32(signalingNan32);
        Assert.Equal(WasmSynapseSandboxRunner.CanonicalFloat32NanBits, BitConverter.SingleToInt32Bits(canonical32));

        var payloadNan64 = BitConverter.Int64BitsToDouble(0x7FF8000000000005L);
        var request = new WasmSynapseExecutionRequest("nan-mod", ValidWasmHeader, "run", 1_000);

        var result = WasmSynapseSandboxRunner.ExecuteGuarded(
            request,
            meter =>
            {
                meter.ConsumeOrThrow(5);
                return payloadNan64;
            });

        Assert.True(result.Succeeded);
        Assert.Equal(15UL, result.FuelConsumed);
        Assert.Equal(
            WasmSynapseSandboxRunner.CanonicalFloat64NanBits,
            BitConverter.DoubleToInt64Bits(result.CanonicalNumericOutput));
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
