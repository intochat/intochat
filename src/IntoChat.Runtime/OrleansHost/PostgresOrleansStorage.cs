using System.Buffers;
using System.Collections.Concurrent;
using DigitalBrain;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.State;
using Microsoft.Extensions.Options;
using Orleans.Journaling;
using Orleans.Storage;

namespace IntoChat.Host.Storage;

public sealed class BrainStateGrainStorage(string storeName, IBrainStateStore store, IGrainStorageSerializer serializer) : IGrainStorage
{
    private readonly string _storeName = !string.IsNullOrWhiteSpace(storeName) ? storeName : throw new ArgumentException("Store name required.", nameof(storeName));
    private readonly IBrainStateStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly IGrainStorageSerializer _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));

    public async Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var ownerKey = grainId.ToString();
        var brain = PostgresBrainStateStore.InferBrainFromGrainKey(grainId.Key.ToString() ?? ownerKey);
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
        var brain = PostgresBrainStateStore.InferBrainFromGrainKey(grainId.Key.ToString() ?? ownerKey);
        var binary = _serializer.Serialize(grainState.State);
        var expected = string.IsNullOrEmpty(grainState.ETag) ? new BrainRecordStamp(false, 0, null) : new BrainRecordStamp(true, 0, grainState.ETag);
        var stamp = await _store.WriteRecordAsync(brain, _storeName, ownerKey, stateName, binary.ToMemory(), typeof(T).FullName, expected, CancellationToken.None).ConfigureAwait(false);
        grainState.RecordExists = true;
        grainState.ETag = stamp.ETag;
    }

    public async Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var ownerKey = grainId.ToString();
        var brain = PostgresBrainStateStore.InferBrainFromGrainKey(grainId.Key.ToString() ?? ownerKey);
        var expected = string.IsNullOrEmpty(grainState.ETag) ? new BrainRecordStamp(false, 0, null) : new BrainRecordStamp(true, 0, grainState.ETag);
        _ = await _store.ClearRecordAsync(brain, _storeName, ownerKey, stateName, expected, CancellationToken.None).ConfigureAwait(false);
        grainState.State = default!;
        grainState.RecordExists = false;
        grainState.ETag = null;
    }
}

public sealed class PostgresJournalStorageProvider : IJournalStorageProvider
{
    private readonly IBrainStateStore _stateStore;
    private readonly IBrainJournalMetadataStore _metaStore;
    private readonly string _formatKey;

    public PostgresJournalStorageProvider(
        IBrainStateStore stateStore,
        IBrainJournalMetadataStore metaStore,
        IOptions<JournaledStateManagerOptions>? options = null)
    {
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _metaStore = metaStore ?? throw new ArgumentNullException(nameof(metaStore));
        _formatKey = options?.Value.JournalFormatKey ?? string.Empty;
    }

    public IJournalStorage CreateStorage(JournalId journalId) => new BrainJournalStorage(_stateStore, _metaStore, journalId, _formatKey);

    private sealed class BrainJournalStorage(
        IBrainStateStore stateStore,
        IBrainJournalMetadataStore metaStore,
        JournalId journalId,
        string configuredFormatKey) : IJournalStorage
    {
        private readonly string _rawKey = journalId.ToString();
        private readonly BrainId _brain = PostgresBrainStateStore.InferBrainFromJournalKey(journalId.ToString());

        public bool IsCompactionRequested => false;

        public ValueTask<bool> CreateIfNotExistsAsync(IReadOnlyDictionary<string, string>? metadata, CancellationToken cancellationToken = default)
            => metaStore.CreateJournalMetadataIfNotExistsAsync(_rawKey, configuredFormatKey, metadata, cancellationToken);

        public async ValueTask<IJournalMetadata?> GetMetadataAsync(CancellationToken cancellationToken = default)
            => await metaStore.GetJournalMetadataAsync(_rawKey, cancellationToken).ConfigureAwait(false) is { } meta
                ? new JournalMetadata(meta.FormatKey, meta.ETag, meta.Properties)
                : null;

        public async ValueTask<IJournalMetadata?> UpdateMetadataAsync(
            IReadOnlyDictionary<string, string>? set = null,
            IEnumerable<string>? remove = null,
            string? expectedETag = null,
            CancellationToken cancellationToken = default)
            => await metaStore.UpdateJournalMetadataAsync(_rawKey, set, remove, expectedETag, cancellationToken).ConfigureAwait(false) is { } meta
                ? new JournalMetadata(meta.FormatKey, meta.ETag, meta.Properties)
                : null;

        public async ValueTask ReadAsync(IJournalStorageConsumer consumer, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(consumer);
            var metadata = await GetMetadataAsync(cancellationToken).ConfigureAwait(false);
            if (metadata is null) { consumer.Complete(JournalMetadata.Empty); return; }
            var segments = new List<ReadOnlyMemory<byte>>();
            await foreach (var segment in stateStore.ReadWalSegmentsAsync(_brain, string.Empty, _rawKey, cancellationToken).ConfigureAwait(false))
            {
                segments.Add(segment);
            }
            if (segments.Count == 0) { consumer.Complete(metadata); return; }
            consumer.Read(segments, metadata, complete: true);
        }

        public ValueTask AppendAsync(ReadOnlySequence<byte> value, CancellationToken cancellationToken = default)
            => value.IsEmpty
                ? ValueTask.CompletedTask
                : stateStore.AppendWalSegmentAsync(_brain, string.Empty, _rawKey, value.IsSingleSegment ? value.First : value.ToArray(), cancellationToken);

        public ValueTask ReplaceAsync(ReadOnlySequence<byte> value, CancellationToken cancellationToken = default)
            => stateStore.ReplaceWalSnapshotAsync(_brain, string.Empty, _rawKey, value.IsEmpty ? ReadOnlyMemory<byte>.Empty : (value.IsSingleSegment ? value.First : value.ToArray()), cancellationToken);

        public ValueTask DeleteAsync(CancellationToken cancellationToken = default)
            => metaStore.DeleteJournalAsync(_rawKey, cancellationToken);
    }
}

public sealed class InMemoryJournalStorageProvider(
    InMemoryBrainStateStore store,
    IOptions<JournaledStateManagerOptions>? options = null) : IJournalStorageProvider
{
    private readonly PostgresJournalStorageProvider _inner = new(store, store, options);

    public IJournalStorage CreateStorage(JournalId journalId) => _inner.CreateStorage(journalId);
}

public sealed class InMemoryReminderTable : IReminderTable
{
    private readonly ConcurrentDictionary<(string GrainId, string Name), ReminderEntry> _rows = new();

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<ReminderTableData> ReadRows(GrainId grainId)
    {
        var gid = grainId.ToString();
        return Task.FromResult(new ReminderTableData([.. _rows.Where(kv => string.Equals(kv.Key.GrainId, gid, StringComparison.Ordinal)).Select(static kv => kv.Value)]));
    }

    public Task<ReminderTableData> ReadRows(uint begin, uint end)
        => Task.FromResult(new ReminderTableData([.. _rows.Values.Where(e => InRange(e.GrainId.GetUniformHashCode(), begin, end))]));

    public Task<ReminderEntry?> ReadRow(GrainId grainId, string reminderName)
        => Task.FromResult(_rows.TryGetValue((grainId.ToString(), reminderName), out var entry) ? entry : null);

    public Task<string?> UpsertRow(ReminderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var nextEtag = Guid.NewGuid().ToString("N");
        entry.ETag = nextEtag;
        _rows[(entry.GrainId.ToString(), entry.ReminderName)] = entry;
        return Task.FromResult<string?>(nextEtag);
    }

    public Task<bool> RemoveRow(GrainId grainId, string reminderName, string eTag)
    {
        var key = (grainId.ToString(), reminderName);
        if (_rows.TryGetValue(key, out var existing) && string.Equals(existing.ETag, eTag, StringComparison.Ordinal))
        {
            return Task.FromResult(_rows.TryRemove(key, out _));
        }
        return Task.FromResult(false);
    }

    public Task TestOnlyClearTable()
    {
        _rows.Clear();
        return Task.CompletedTask;
    }

    private static bool InRange(uint hash, uint begin, uint end)
        => begin < end ? (hash > begin && hash <= end) : (hash > begin || hash <= end);
}
