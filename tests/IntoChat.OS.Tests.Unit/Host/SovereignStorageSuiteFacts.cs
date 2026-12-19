using System.Buffers;
using System.Text;
using System.Xml.Linq;
using DigitalBrain;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using Microsoft.Extensions.Configuration;
using Orleans.Journaling;
using Orleans.Runtime;

namespace IntoChat.OS.Tests.Unit.Host;

public sealed class SovereignStorageSuiteFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void StateHome_ResolvesAmnesicAndMemoryTokensWithoutTouchingDisk()
    {
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [RuntimeOptions.Default.HomeKey] = StateHome.AmnesicToken,
            })
            .Build();

        var home = StateHome.Resolve(cfg, RuntimeOptions.Default).EnsureCreated();
        Assert.True(home.IsInMemory);
        Assert.Equal(string.Empty, home.Path);
        Assert.Equal(string.Empty, home.State);
    }

    [Fact]
    public async Task SqliteBrainStateStore_PersistsRecordsWalSegmentsRemindersAndSealedDataProtectionKeysAcrossReopen()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ic-sov-suite-" + Guid.NewGuid().ToString("N"));
        try
        {
            var home = new SovereignHome(
                SovereignPersistenceMode.PortableStateful,
                tempRoot,
                IsInMemory: false,
                MasterKeyCustodyKind.PortableFido2);
            var keyBytes = Enumerable.Range(1, 32).Select(static i => (byte)i).ToArray();
            var custody = new ConfiguredMasterKeyCustody(keyBytes);
            var brain = new BrainId("owner");

            using (var store1 = new SqliteBrainStateStore(home, custody))
            {
                var stamp = await store1.WriteRecordAsync(
                    brain,
                    "platform",
                    "neuron/owner/chat",
                    "state",
                    Encoding.UTF8.GetBytes("{\"hello\":1}"),
                    "ChatState",
                    new BrainRecordStamp(false, 0, null),
                    Ct);
                Assert.True(stamp.Exists);
                Assert.Equal(1, stamp.Version);

                var walProvider = new SqliteJournalStorageProvider(store1);
                var wal = walProvider.CreateStorage(new JournalId("durable/owner/turn-1"));
                Assert.True(await wal.CreateIfNotExistsAsync(new Dictionary<string, string> { ["k"] = "v" }, Ct));
                await wal.AppendAsync(new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes("entry-1\n")), Ct);
                await wal.AppendAsync(new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes("entry-2\n")), Ct);

                var reminders = new SqliteReminderTable(store1);
                var remTag = await reminders.UpsertRow(new Orleans.ReminderEntry
                {
                    GrainId = GrainId.Create("neuron", "owner/timer"),
                    ReminderName = "tick",
                    StartAt = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc),
                    Period = TimeSpan.FromMinutes(5),
                });
                Assert.False(string.IsNullOrEmpty(remTag));

                var dpRepo = new BrainStateDataProtectionRepository(store1);
                dpRepo.StoreElement(new XElement("key", new XAttribute("id", "k-1"), new XElement("secret", "super-secret")), "key-1");
            }

            // Reopen a brand new SqliteBrainStateStore against the same Portable root and verify 100% durability + AEAD unsealing!
            using (var store2 = new SqliteBrainStateStore(home, custody))
            {
                var loaded = await store2.ReadRecordAsync(brain, "platform", "neuron/owner/chat", "state", Ct);
                Assert.NotNull(loaded);
                Assert.Equal("{\"hello\":1}", Encoding.UTF8.GetString(loaded.Bytes));

                var walProvider2 = new SqliteJournalStorageProvider(store2);
                var wal2 = walProvider2.CreateStorage(new JournalId("durable/owner/turn-1"));
                var collector = new CollectingJournalConsumer();
                await wal2.ReadAsync(collector, Ct);
                Assert.Equal("entry-1\nentry-2\n", Encoding.UTF8.GetString(collector.Bytes.ToArray()));

                var reminders2 = new SqliteReminderTable(store2);
                var remRow = await reminders2.ReadRow(GrainId.Create("neuron", "owner/timer"), "tick");
                Assert.NotNull(remRow);
                Assert.Equal(TimeSpan.FromMinutes(5), remRow.Period);

                var dpRepo2 = new BrainStateDataProtectionRepository(store2);
                var elem = Assert.Single(dpRepo2.GetAllElements());
                Assert.Equal("super-secret", elem.Element("secret")?.Value);
            }

            // Verify raw system.vault.db does NOT contain plaintext "super-secret" (AEAD-sealed at rest)
            var rawDbBytes = await File.ReadAllBytesAsync(home.SystemVaultDbPath, Ct);
            var rawAscii = Encoding.UTF8.GetString(rawDbBytes);
            Assert.DoesNotContain("super-secret", rawAscii, StringComparison.Ordinal);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SlabVectorAndSealedCasStores_SupportSimdHybridSearchInhibitoryForgettingAndZeroDiskAmnesicMode()
    {
        var nonExistentRoot = Path.Combine(Path.GetTempPath(), "ic-amnesic-never-created-" + Guid.NewGuid().ToString("N"));
        var amnesicHome = new SovereignHome(
            SovereignPersistenceMode.PortableAmnesic,
            nonExistentRoot,
            IsInMemory: true,
            MasterKeyCustodyKind.EphemeralRam);
        var brain = new BrainId("owner");

        var vectors = new SlabBrainVectorStore(amnesicHome);
        await vectors.UpsertBatchAsync(
            brain,
            "episodic",
            [
                new VectorCompassEntry("e1", "note", "Sunset at beach", "Golden orange horizon over ocean waves", [0.9f, 0.1f, 0.0f, 0.0f], 1000),
                new VectorCompassEntry("e2", "note", "Compiler design", "Static SSA register allocation pass", [0.0f, 0.1f, 0.9f, 0.0f], 2000),
            ],
            Ct);

        var hits = await vectors.SearchTopKAsync(brain, "episodic", new float[] { 0.88f, 0.12f, 0.0f, 0.0f }, "sunset waves", null, 5, Ct);
        Assert.NotEmpty(hits);
        Assert.Equal("e1", hits[0].EntryId);

        // Non-destructive inhibitory forgetting suppresses e1 from future recall
        await vectors.InhibitEntryAsync(brain, "e1", 3000, Ct);
        var afterInhibit = await vectors.SearchTopKAsync(brain, "episodic", new float[] { 0.88f, 0.12f, 0.0f, 0.0f }, "sunset", null, 5, Ct);
        Assert.DoesNotContain(afterInhibit, static h => h.EntryId == "e1");

        var cas = new SealedCasBlobStore(amnesicHome);
        var sha = await cas.PutContentAsync(brain, Encoding.UTF8.GetBytes("sovereign-media-payload"), Ct);
        var readBack = await cas.GetContentAsync(brain, sha, Ct);
        Assert.Equal("sovereign-media-payload", Encoding.UTF8.GetString(readBack!));

        // Zero disk trace in Amnesic mode!
        Assert.False(Directory.Exists(nonExistentRoot));
    }

    private sealed class CollectingJournalConsumer : IJournalStorageConsumer
    {
        public List<byte> Bytes { get; } = [];

        public void Read(JournalBufferReader buffer, IJournalMetadata? metadata)
        {
            var chunk = buffer.ToArray();
            if (chunk.Length > 0)
            {
                Bytes.AddRange(chunk);
                buffer.Skip(chunk.Length);
            }
        }
    }
}
