using System.Text.Json;
using IntoChat.Memory;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Memory.Tests.Unit;

public sealed class Wave8SqliteWalFtsMemoryFacts
{
    [Fact]
    public async Task SqliteWalFtsPersistence_UpsertsSearchesDeletesAndSurvivesRestart()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-mem-w8-{Guid.NewGuid():N}");
        var now = TimeProvider.System.GetUtcNow();
        var options = Options.Create(new MemoryOptions { StorageDirectory = tempDir });

        try
        {
            var store1 = new HybridVectorMemoryStore(embedder: new DeterministicMemoryEmbedder(), options: options);
            _ = await store1.UpsertAsync(new MemoryItem(
                "w8-1", "owner", "owner", MemoryKind.Rule,
                "Sovereign Storage", "Use SQLite WAL and FTS5 for incremental durability", "cid-1", 9, now), ct);
            _ = await store1.UpsertAsync(new MemoryItem(
                "w8-2", "owner", "owner", MemoryKind.Fact,
                "Ephemeral Scratch", "Temporary draft item to be deleted", "cid-2", 5, now), ct);

            Assert.True(File.Exists(Path.Combine(tempDir, "memory.db")));

            var hits = await store1.SearchAsync(new MemorySearchQuery("owner", "SQLite WAL: FTS5!", ["owner"], Limit: 5), ct);
            Assert.Contains(hits, static h => h.Item.Id == "w8-1");

            Assert.True(await store1.DeleteAsync("owner", "w8-2", ct));

            var store2 = new HybridVectorMemoryStore(embedder: new DeterministicMemoryEmbedder(), options: options);
            Assert.NotNull(await store2.GetAsync("owner", "w8-1", ["owner"], ct));
            Assert.Null(await store2.GetAsync("owner", "w8-2", ["owner"], ct));
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public async Task LegacyJsonSnapshot_MigratesAutomaticallyToSqliteWal()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-mem-mig-{Guid.NewGuid():N}");
        var now = TimeProvider.System.GetUtcNow();
        Directory.CreateDirectory(tempDir);

        try
        {
            var legacyItem = new MemoryItem(
                "legacy-1", "owner", "owner", MemoryKind.Decision,
                "Legacy Migration", "Imported from memory-items.json into SQLite WAL", "cid-legacy", 8, now);
            var legacyPath = Path.Combine(tempDir, "memory-items.json");
            await File.WriteAllTextAsync(
                legacyPath,
                JsonSerializer.Serialize([legacyItem], MemoryContractsJsonContext.Default.MemoryItemArray),
                ct);

            var options = Options.Create(new MemoryOptions { StorageDirectory = tempDir });
            var store = new HybridVectorMemoryStore(embedder: new DeterministicMemoryEmbedder(), options: options);

            var loaded = await store.GetAsync("owner", "legacy-1", ["owner"], ct);
            Assert.NotNull(loaded);
            Assert.Equal("Legacy Migration", loaded.Title);
            Assert.True(File.Exists(Path.Combine(tempDir, "memory.db")));
            Assert.True(File.Exists(legacyPath + ".migrated"));
            Assert.False(File.Exists(legacyPath));
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }
}
