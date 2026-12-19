using System.Buffers;
using DigitalBrain;
using DigitalBrain.State;
using Microsoft.Data.Sqlite;
using Orleans;
using Orleans.Journaling;
using Orleans.Reminders;
using Orleans.Runtime;
using Orleans.Serialization;
using Orleans.Storage;

namespace IntoChat.OS.Host.Storage;

public sealed class SqliteGrainStorage : IGrainStorage
{
    private readonly string _storeName;
    private readonly SqliteBrainStateStore _store;
    private readonly IGrainStorageSerializer _serializer;

    public SqliteGrainStorage(string storeName, SqliteBrainStateStore store, IGrainStorageSerializer serializer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
        _storeName = storeName;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
    }

    public async Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var ownerKey = grainId.ToString();
        var brain = SqliteBrainStateStore.InferBrainFromGrainKey(grainId.Key.ToString() ?? ownerKey);
        var record = await _store.ReadRecordAsync(brain, _storeName, ownerKey, stateName, CancellationToken.None).ConfigureAwait(false);
        if (record is null || record.Bytes.Length == 0)
        {
            grainState.RecordExists = false;
            grainState.ETag = null;
            return;
        }

        grainState.State = _serializer.Deserialize<T>(new BinaryData(record.Bytes));
        grainState.RecordExists = true;
        grainState.ETag = record.Stamp.ETag;
    }

    public async Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var ownerKey = grainId.ToString();
        var brain = SqliteBrainStateStore.InferBrainFromGrainKey(grainId.Key.ToString() ?? ownerKey);
        var binary = _serializer.Serialize(grainState.State);
        var expected = string.IsNullOrEmpty(grainState.ETag)
            ? new BrainRecordStamp(false, 0, null)
            : new BrainRecordStamp(true, 0, grainState.ETag);
        var stamp = await _store.WriteRecordAsync(brain, _storeName, ownerKey, stateName, binary.ToMemory(), typeof(T).FullName, expected, CancellationToken.None).ConfigureAwait(false);
        grainState.RecordExists = true;
        grainState.ETag = stamp.ETag;
    }

    public async Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var ownerKey = grainId.ToString();
        var brain = SqliteBrainStateStore.InferBrainFromGrainKey(grainId.Key.ToString() ?? ownerKey);
        var expected = string.IsNullOrEmpty(grainState.ETag)
            ? new BrainRecordStamp(false, 0, null)
            : new BrainRecordStamp(true, 0, grainState.ETag);
        _ = await _store.ClearRecordAsync(brain, _storeName, ownerKey, stateName, expected, CancellationToken.None).ConfigureAwait(false);
        grainState.State = default!;
        grainState.RecordExists = false;
        grainState.ETag = null;
    }
}

public sealed class SqliteJournalStorageProvider : IJournalStorageProvider
{
    private readonly SqliteBrainStateStore _store;
    private readonly string _formatKey;

    public SqliteJournalStorageProvider(SqliteBrainStateStore store, Microsoft.Extensions.Options.IOptions<JournaledStateManagerOptions>? options = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _formatKey = options?.Value.JournalFormatKey ?? string.Empty;
    }

    public IJournalStorage CreateStorage(JournalId journalId) => new SqliteJournalStorage(_store, journalId, _formatKey);

    private sealed class SqliteJournalStorage(SqliteBrainStateStore store, JournalId journalId, string configuredFormatKey) : IJournalStorage
    {
        private readonly string _rawKey = journalId.ToString();
        private readonly BrainId _brain = SqliteBrainStateStore.InferBrainFromJournalKey(journalId.ToString());

        public bool IsCompactionRequested => false;

        public ValueTask<bool> CreateIfNotExistsAsync(IReadOnlyDictionary<string, string>? metadata, CancellationToken cancellationToken = default)
            => store.CreateJournalMetadataIfNotExistsAsync(_rawKey, configuredFormatKey, metadata, cancellationToken);

        public async ValueTask<IJournalMetadata?> GetMetadataAsync(CancellationToken cancellationToken = default)
            => await store.GetJournalMetadataAsync(_rawKey, cancellationToken).ConfigureAwait(false) is { } meta
                ? new JournalMetadata(meta.FormatKey, meta.ETag, meta.Properties)
                : null;

        public async ValueTask<IJournalMetadata?> UpdateMetadataAsync(
            IReadOnlyDictionary<string, string>? set = null,
            IEnumerable<string>? remove = null,
            string? expectedETag = null,
            CancellationToken cancellationToken = default)
            => await store.UpdateJournalMetadataAsync(_rawKey, set, remove, expectedETag, cancellationToken).ConfigureAwait(false) is { } meta
                ? new JournalMetadata(meta.FormatKey, meta.ETag, meta.Properties)
                : null;

        public async ValueTask ReadAsync(IJournalStorageConsumer consumer, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(consumer);
            var metadata = await GetMetadataAsync(cancellationToken).ConfigureAwait(false);
            if (metadata is null)
            {
                consumer.Complete(JournalMetadata.Empty);
                return;
            }

            var segments = new List<ReadOnlyMemory<byte>>();
            await foreach (var segment in store.ReadWalSegmentsAsync(_brain, string.Empty, _rawKey, cancellationToken).ConfigureAwait(false))
            {
                segments.Add(segment);
            }

            if (segments.Count == 0)
            {
                consumer.Complete(metadata);
                return;
            }

            consumer.Read(segments, metadata, complete: true);
        }

        public ValueTask AppendAsync(ReadOnlySequence<byte> value, CancellationToken cancellationToken = default)
            => value.IsEmpty
                ? ValueTask.CompletedTask
                : store.AppendWalSegmentAsync(_brain, string.Empty, _rawKey, value.IsSingleSegment ? value.First : value.ToArray(), cancellationToken);

        public ValueTask ReplaceAsync(ReadOnlySequence<byte> value, CancellationToken cancellationToken = default)
            => store.ReplaceWalSnapshotAsync(_brain, string.Empty, _rawKey, value.IsEmpty ? ReadOnlyMemory<byte>.Empty : (value.IsSingleSegment ? value.First : value.ToArray()), cancellationToken);

        public ValueTask DeleteAsync(CancellationToken cancellationToken = default)
            => store.DeleteJournalAsync(_rawKey, cancellationToken);
    }
}

public sealed class SqliteReminderTable(SqliteBrainStateStore store) : IReminderTable
{
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        _ = store.SystemConnectionString;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public async Task<ReminderTableData> ReadRows(GrainId grainId)
        => new(await SqliteConnectionHelper.QueryListAsync(
            store.SystemConnectionString,
            "SELECT grain_id, reminder_name, start_at_ticks, period_ticks, etag FROM orleans_reminders WHERE grain_id = $gid;",
            ToReminderEntry,
            CancellationToken.None,
            ("$gid", grainId.ToString())).ConfigureAwait(false));

    public async Task<ReminderTableData> ReadRows(uint begin, uint end)
    {
        var all = await SqliteConnectionHelper.QueryListAsync(
            store.SystemConnectionString,
            "SELECT grain_id, reminder_name, start_at_ticks, period_ticks, etag, grain_hash FROM orleans_reminders;",
            static reader => (Entry: ToReminderEntry(reader), Hash: unchecked((uint)reader.GetInt64(5))),
            CancellationToken.None).ConfigureAwait(false);
        return new ReminderTableData([.. all.Where(x => InRange(x.Hash, begin, end)).Select(static x => x.Entry)]);
    }

    public Task<ReminderEntry?> ReadRow(GrainId grainId, string reminderName)
        => SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            store.SystemConnectionString,
            "SELECT grain_id, reminder_name, start_at_ticks, period_ticks, etag FROM orleans_reminders WHERE grain_id = $gid AND reminder_name = $name;",
            ToReminderEntry,
            CancellationToken.None,
            ("$gid", grainId.ToString()),
            ("$name", reminderName)).AsTask();

    public Task<string?> UpsertRow(ReminderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var connStr = store.SystemConnectionString;
        return SqliteConnectionHelper.WithGateAsync(store.SystemWriteGate, async () =>
        {
            var nextEtag = Guid.NewGuid().ToString("N");
            long hash = entry.GrainId.GetUniformHashCode();
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr,
                "INSERT INTO orleans_reminders (grain_id, reminder_name, grain_hash, start_at_ticks, period_ticks, etag) VALUES ($gid, $name, $hash, $start, $period, $etag) ON CONFLICT(grain_id, reminder_name) DO UPDATE SET grain_hash = excluded.grain_hash, start_at_ticks = excluded.start_at_ticks, period_ticks = excluded.period_ticks, etag = excluded.etag;",
                CancellationToken.None,
                ("$gid", entry.GrainId.ToString()),
                ("$name", entry.ReminderName),
                ("$hash", hash),
                ("$start", entry.StartAt.ToUniversalTime().Ticks),
                ("$period", entry.Period.Ticks),
                ("$etag", nextEtag)).ConfigureAwait(false);
            return (string?)nextEtag;
        }, CancellationToken.None).AsTask();
    }

    public Task<bool> RemoveRow(GrainId grainId, string reminderName, string eTag)
    {
        var connStr = store.SystemConnectionString;
        return SqliteConnectionHelper.WithGateAsync(store.SystemWriteGate, async () =>
        {
            var deleted = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr,
                "DELETE FROM orleans_reminders WHERE grain_id = $gid AND reminder_name = $name AND etag = $etag;",
                CancellationToken.None,
                ("$gid", grainId.ToString()),
                ("$name", reminderName),
                ("$etag", eTag ?? string.Empty)).ConfigureAwait(false);
            return deleted > 0;
        }, CancellationToken.None).AsTask();
    }

    public Task TestOnlyClearTable()
    {
        var connStr = store.SystemConnectionString;
        return SqliteConnectionHelper.WithGateAsync(
            store.SystemWriteGate,
            async () => _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(connStr, "DELETE FROM orleans_reminders;", CancellationToken.None).ConfigureAwait(false),
            CancellationToken.None).AsTask();
    }

    private static ReminderEntry ToReminderEntry(SqliteDataReader reader) => new()
    {
        GrainId = GrainId.Parse(reader.GetString(0)),
        ReminderName = reader.GetString(1),
        StartAt = new DateTime(reader.GetInt64(2), DateTimeKind.Utc),
        Period = TimeSpan.FromTicks(reader.GetInt64(3)),
        ETag = reader.GetString(4),
    };

    private static bool InRange(uint hash, uint begin, uint end)
        => begin < end ? (hash > begin && hash <= end) : (hash > begin || hash <= end);
}
