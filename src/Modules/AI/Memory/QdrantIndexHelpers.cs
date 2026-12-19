using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Memory;

internal static class QdrantIndexHelpers
{
    internal static Guid DeterministicPointId(string brainId, string collection, string documentId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{brainId}:{collection}:{documentId}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    internal static string ResolveRemoteCollectionName(string logicalCollection, int vectorSize)
        => vectorSize > 0 && vectorSize != HybridMemoryEmbedder.LocalDimension
            ? $"{logicalCollection}_v2_{vectorSize}"
            : logicalCollection;

    internal static bool TryAddBounded<TKey>(
        ConcurrentDictionary<TKey, byte> map,
        ConcurrentQueue<TKey> order,
        TKey key,
        int maxEntries) where TKey : notnull
    {
        if (!map.TryAdd(key, 0))
        {
            return false;
        }

        order.Enqueue(key);
        while (map.Count > maxEntries && order.TryDequeue(out var oldest))
        {
            map.TryRemove(oldest, out _);
        }

        return true;
    }

    internal static PersonalMemoryHit? TryProjectPayloadHit(
        string logicalCollection,
        Guid pointId,
        IReadOnlyDictionary<string, string> payload,
        double score,
        PersonalMemorySearchRequest request,
        ILogger logger)
    {
        var kind = GetPayload(payload, "kind") ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(request.Kind) && !string.Equals(kind, request.Kind, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(request.Project) && !string.Equals(GetPayload(payload, "project"), request.Project, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var participants = LocalHybridVectorMemoryIndex.ParseParticipantsMeta(GetPayload(payload, "participants"), logger);
        if (!string.IsNullOrWhiteSpace(request.Person)
            && (participants is null || !participants.Any(p => p.Contains(request.Person, StringComparison.OrdinalIgnoreCase))))
        {
            return null;
        }

        var title = GetPayload(payload, "title") ?? string.Empty;
        var text = GetPayload(payload, "text") ?? string.Empty;
        DateTimeOffset? occurredAt = DateTimeOffset.TryParse(GetPayload(payload, "occurredAt"), out var ts) ? ts : null;
        var snippet = text.Length <= 240 ? text : text[..240] + "…";
        return new PersonalMemoryHit(
            GetPayload(payload, "docId") ?? pointId.ToString("D"), logicalCollection, kind, title, snippet, score, occurredAt,
            GetPayload(payload, "recordingFileId"), GetPayload(payload, "meetingEventRef"), participants,
            GetPayload(payload, "language"), GetPayload(payload, "memoryId") ?? GetPayload(payload, "docId") ?? pointId.ToString("D"));
    }

    internal static Dictionary<string, string> BuildPayload(string brainId, string collection, VectorMemoryDocument doc)
    {
        var payload = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["brainId"] = brainId,
            ["source"] = collection,
            ["docId"] = doc.Id,
            ["memoryId"] = string.IsNullOrWhiteSpace(doc.MemoryId) ? doc.Id : doc.MemoryId!,
            ["kind"] = doc.Kind,
            ["title"] = doc.Title,
            ["text"] = doc.Text,
        };
        if (doc.OccurredAt is { } occurredAt)
        {
            payload["occurredAt"] = occurredAt.ToString("O");
            payload["occurredAtMs"] = occurredAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        }

        LocalHybridVectorMemoryIndex.PopulateOptionalMetadata(payload, doc);
        return payload;
    }

    internal static string? GetPayload(IReadOnlyDictionary<string, string> payload, string key)
        => payload.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    internal static bool HasConfiguredEndpoint(IConfiguration? configuration)
    {
        var raw = configuration?.GetConnectionString("qdrant")
            ?? configuration?["Qdrant:Endpoint"]
            ?? Environment.GetEnvironmentVariable("QDRANT_URL");
        if (string.IsNullOrWhiteSpace(raw)) { return false; }

        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("Endpoint=", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(part["Endpoint=".Length..]))
            {
                return true;
            }
        }

        return raw.StartsWith("http", StringComparison.OrdinalIgnoreCase);
    }
}
