using System.Buffers;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.State;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orleans.Journaling;

namespace IntoChat.OrleansHost
{
    public static class PostgresJournalHostingExtensions
    {
        public static ISiloBuilder AddPostgresJournalStorage(this ISiloBuilder silo, string providerName = "Default")
        {
            ArgumentNullException.ThrowIfNull(silo);
            ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
            return silo.AddJournalStorage<IntoChat.Host.Storage.PostgresJournalStorageProvider>(
                providerName,
                static sp =>
                {
                    var stateStore = sp.GetRequiredService<IBrainStateStore>();
                    var metaStore = stateStore as IBrainJournalMetadataStore
                        ?? throw new InvalidOperationException($"Registered {nameof(IBrainStateStore)} ({stateStore.GetType().Name}) must implement {nameof(IBrainJournalMetadataStore)}.");
                    return new IntoChat.Host.Storage.PostgresJournalStorageProvider(stateStore, metaStore, sp.GetService<IOptions<JournaledStateManagerOptions>>());
                });
        }
    }
}

namespace IntoChat.Host.Storage
{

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
}
