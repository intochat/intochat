using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Orleans.Storage;

namespace IntoChat.OS.Modules.Infrastructure.Storage;


public sealed class QdrantBrainVectorStore(
    SlabBrainVectorStore localSlab,
    IQdrant? qdrant = null) : IBrainVectorStore
{
    private static readonly string[] DefaultCollections =
    [
        "brain_episodic_summaries",
        "brain_transcript_chunks",
        "gi_episodes",
        "gi_zettels",
        "gi_episode_journal",
        "gi_overrides",
        "gi_commits",
    ];

    private readonly ConcurrentDictionary<string, byte> _knownCollections = new(
        DefaultCollections.Select(static c => new KeyValuePair<string, byte>(c, 0)),
        StringComparer.Ordinal);

    public async ValueTask UpsertBatchAsync(
        BrainId brain,
        string collection,
        IReadOnlyList<VectorCompassEntry> entries,
        CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(collection))
        {
            _knownCollections.TryAdd(collection, 0);
        }

        await localSlab.UpsertBatchAsync(brain, collection, entries, ct).ConfigureAwait(false);
        if (qdrant is null || entries.Count == 0)
        {
            return;
        }

        var dim = entries[0].Vector?.Length ?? 0;
        if (dim <= 0)
        {
            return;
        }

        await qdrant.EnsureCollectionAsync(collection, dim, ct).ConfigureAwait(false);
        var points = new List<QdrantPoint>(entries.Count);
        foreach (var e in entries)
        {
            if (e.Vector is not { Length: > 0 })
            {
                continue;
            }

            var payload = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["brainId"] = brain.Value,
                ["entryId"] = e.EntryId,
                ["kind"] = e.Kind,
                ["title"] = e.Title,
                ["text"] = e.Text,
                ["occurredAtUnixMs"] = e.OccurredAtUnixMs.ToString(CultureInfo.InvariantCulture),
            };
            if (e.Metadata is not null)
            {
                foreach (var (k, v) in e.Metadata)
                {
                    payload[k] = v;
                }
            }

            points.Add(new QdrantPoint(DeterministicPointGuid(brain.Value, collection, e.EntryId), e.Vector, payload));
        }

        if (points.Count > 0)
        {
            await qdrant.UpsertAsync(collection, [.. points], ct).ConfigureAwait(false);
        }
    }

    public async ValueTask<IReadOnlyList<VectorCompassHit>> SearchTopKAsync(
        BrainId brain,
        string? collection,
        ReadOnlyMemory<float> queryVector,
        string? lexicalQuery,
        VectorCompassFilter? filter,
        int topK,
        CancellationToken ct = default)
    {
        if (qdrant is not null && !string.IsNullOrWhiteSpace(collection) && !queryVector.IsEmpty)
        {
            var qFilter = new QdrantFilter(
                BrainId: brain.Value,
                Source: filter?.Kind,
                From: filter?.FromUnixMs is { } f ? DateTimeOffset.FromUnixTimeMilliseconds(f) : null,
                To: filter?.ToUnixMs is { } t ? DateTimeOffset.FromUnixTimeMilliseconds(t) : null);
            var qHits = await qdrant.SearchAsync(collection, queryVector.ToArray(), qFilter, topK, ct).ConfigureAwait(false);
            if (qHits.Length > 0)
            {
                return [.. qHits.Select(h => new VectorCompassHit(
                    h.Payload.GetValueOrDefault("entryId") ?? h.Id.ToString("N"),
                    collection,
                    h.Payload.GetValueOrDefault("kind") ?? "memory",
                    h.Payload.GetValueOrDefault("title") ?? string.Empty,
                    h.Payload.GetValueOrDefault("text") ?? string.Empty,
                    h.Score,
                    long.TryParse(h.Payload.GetValueOrDefault("occurredAtUnixMs"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ts) ? ts : 0L,
                    h.Payload))];
            }
        }

        return await localSlab.SearchTopKAsync(brain, collection, queryVector, lexicalQuery, filter, topK, ct).ConfigureAwait(false);
    }

    public async ValueTask InhibitEntryAsync(BrainId brain, string entryId, long inhibitedAtUnixMs, CancellationToken ct = default)
    {
        await localSlab.InhibitEntryAsync(brain, entryId, inhibitedAtUnixMs, ct).ConfigureAwait(false);
        if (qdrant is null)
        {
            return;
        }

        var filter = new QdrantFilter(BrainId: brain.Value, MemoryId: entryId);
        foreach (var collection in _knownCollections.Keys)
        {
            await qdrant.DeleteAsync(collection, filter, ct).ConfigureAwait(false);
        }
    }

    public async ValueTask InhibitEntryAsync(
        BrainId brain,
        string collection,
        string entryId,
        long inhibitedAtUnixMs,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        _knownCollections.TryAdd(collection, 0);
        await localSlab.InhibitEntryAsync(brain, entryId, inhibitedAtUnixMs, ct).ConfigureAwait(false);
        if (qdrant is not null)
        {
            await qdrant.DeleteAsync(collection, new QdrantFilter(BrainId: brain.Value, MemoryId: entryId), ct).ConfigureAwait(false);
        }
    }

    private static Guid DeterministicPointGuid(string brainId, string collection, string entryId)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes($"{brainId}:{collection}:{entryId}"), hash);
        return new Guid(hash[..16]);
    }
}
