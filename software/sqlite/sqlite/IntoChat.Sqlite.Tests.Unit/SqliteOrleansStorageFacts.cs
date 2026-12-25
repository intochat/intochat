using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;

namespace IntoChat.Sqlite.Tests.Unit;

public sealed class SqliteOrleansStorageFacts
{
    private sealed record SampleState(string Name, int Counter);

    private sealed class SimpleJsonSerializer : IGrainStorageSerializer
    {
        public BinaryData Serialize<T>(T? input) => new(JsonSerializer.SerializeToUtf8Bytes(input));
        public T Deserialize<T>(BinaryData input) => JsonSerializer.Deserialize<T>(input.ToMemory().Span)!;
    }

    [Fact]
    public async Task SqliteGrainStorage_PersistsAcrossInstances_EnforcesETag_AndUsesWalMode()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ic-sqlite-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "orleans.db");
        var connStr = $"Data Source={dbPath};Mode=ReadWriteCreate;Pooling=False";
        try
        {
            var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 25, 18, 0, 0, TimeSpan.Zero));
            var serializer = new SimpleJsonSerializer();
            var storage1 = new SqliteGrainStorage("brain-state", connStr, serializer, clock);
            var grainId = GrainId.Create("profile", "owner/default");

            var state1 = new GrainState<SampleState>(new("Alice", 1));
            await storage1.WriteStateAsync("profile", grainId, state1);
            Assert.True(state1.RecordExists);
            Assert.False(string.IsNullOrWhiteSpace(state1.ETag));

            // Verify WAL mode is active
            await using (var conn = new SqliteConnection(connStr))
            {
                await conn.OpenAsync(TestContext.Current.CancellationToken);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA journal_mode;";
                var mode = (string?)await cmd.ExecuteScalarAsync(TestContext.Current.CancellationToken);
                Assert.Equal("wal", mode, ignoreCase: true);
            }

            // Fresh storage instance (simulating Kernel restart) reads persisted state
            var storage2 = new SqliteGrainStorage("brain-state", connStr, serializer, clock);
            var loaded = new GrainState<SampleState>(new("", 0));
            await storage2.ReadStateAsync("profile", grainId, loaded);
            Assert.True(loaded.RecordExists);
            Assert.NotNull(loaded.State);
            Assert.Equal("Alice", loaded.State.Name);
            Assert.Equal(1, loaded.State.Counter);
            Assert.Equal(state1.ETag, loaded.ETag);

            // Stale ETag throws InconsistentStateException
            var stale = new GrainState<SampleState>(new("Bob", 2)) { ETag = "stale-etag" };
            await Assert.ThrowsAsync<InconsistentStateException>(() => storage2.WriteStateAsync("profile", grainId, stale));

            // Clear resets state
            await storage2.ClearStateAsync("profile", grainId, loaded);
            Assert.False(loaded.RecordExists);
            Assert.Null(loaded.ETag);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public async Task SqliteReminderTable_UpsertsReadsAndRemovesByETag()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ic-sqlite-rem-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "orleans.db");
        var connStr = $"Data Source={dbPath};Mode=ReadWriteCreate;Pooling=False";
        try
        {
            var table = new SqliteReminderTable(connStr);
            await table.Init();
            var grainId = GrainId.Create("reminder", "owner/daily");
            var etag = await table.UpsertRow(new ReminderEntry
            {
                GrainId = grainId,
                ReminderName = "tick",
                StartAt = new DateTime(2026, 12, 25, 18, 0, 0, DateTimeKind.Utc),
                Period = TimeSpan.FromMinutes(5),
            });

            Assert.NotNull(etag);
            var row = await table.ReadRow(grainId, "tick");
            Assert.NotNull(row);
            Assert.Equal(etag, row.ETag);

            var byGrain = await table.ReadRows(grainId);
            Assert.Single(byGrain.Reminders);

            Assert.False(await table.RemoveRow(grainId, "tick", "wrong-etag"));
            Assert.True(await table.RemoveRow(grainId, "tick", etag));
            Assert.Null(await table.ReadRow(grainId, "tick"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public void SqliteOrleansStorageProvider_RespectsUseInMemoryAndEnabledFlags()
    {
        var provider = new SqliteOrleansStorageProvider();
        Assert.Equal("sqlite", provider.Name);
        Assert.Equal(50, provider.Priority);

        Assert.True(provider.CanConfigure(new ConfigurationBuilder().Build()));
        Assert.False(provider.CanConfigure(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:Storage:UseInMemory"] = "true" })
            .Build()));
        Assert.False(provider.CanConfigure(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:Software:sqlite:sqlite:Enabled"] = "false" })
            .Build()));
    }
}
