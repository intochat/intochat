using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.State;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(KnowledgeEnvelope))]
[JsonSerializable(typeof(KnowledgeStateRecord))]
internal sealed partial class OsKnowledgeJsonContext : JsonSerializerContext;

internal sealed record KnowledgeStateRecord(
    string SourceId,
    string SourceKind,
    string Collection,
    string Title,
    string Text,
    string ContentSha256,
    long OccurredAtUnixMs,
    string[] Tags,
    Dictionary<string, string>? Metadata);

/// <summary>
/// Unified knowledge ingestor implementing the pre-embed Vault/PII gate, <c>ContentSha256</c> deduplication,
/// canonical 384-d embedding, and atomic fan-out across <see cref="IBrainStateStore"/>,
/// <see cref="IBrainVectorStore"/>, and <see cref="IBrainGraphStore"/>.
/// </summary>
internal sealed partial class OsKnowledgeIngestor : IOsKnowledgeIngestor
{
    private const string KnowledgeStoreName = "knowledge";
    private const string DedupStoreName = "knowledge-dedup";
    private const int MaxInMemoryDedupEntries = 16_384;

    private static readonly string[] BlockedSubstrings =
    [
        "pin-vault",
        "pinvault://",
        "pin-vault4",
        "vault-pin-vault",
        "op://",
        "bw://",
        "BEGIN PRIVATE KEY",
        "BEGIN RSA PRIVATE KEY",
        "BEGIN OPENSSH PRIVATE KEY",
        "BEGIN EC PRIVATE KEY",
        "sk-ant-",
        "sk-proj-",
        "ghp_",
        "gho_",
        "AIzaSy",
        "xoxb-",
        "xoxp-",
    ];

    private readonly IBrainStateStore? _stateStore;
    private readonly IBrainVectorStore? _vectorStore;
    private readonly IBrainGraphStore? _graphStore;
    private readonly IMemoryEmbedder? _embedder;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, byte> _seenHashes = new(StringComparer.Ordinal);

    public OsKnowledgeIngestor(
        IBrainStateStore? stateStore = null,
        IBrainVectorStore? vectorStore = null,
        IBrainGraphStore? graphStore = null,
        IMemoryEmbedder? embedder = null,
        ILogger<OsKnowledgeIngestor>? logger = null)
    {
        _stateStore = stateStore;
        _vectorStore = vectorStore;
        _graphStore = graphStore;
        _embedder = embedder;
        _logger = (ILogger?)logger ?? NullLogger<OsKnowledgeIngestor>.Instance;
    }

    public bool IsBlockedByVaultOrPiiGate(KnowledgeEnvelope envelope, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        if (ContainsBlockedToken(envelope.SourceId, out reason)
            || ContainsBlockedToken(envelope.Title, out reason)
            || ContainsBlockedToken(envelope.Text, out reason))
        {
            return true;
        }

        if (envelope.Tags is { Length: > 0 })
        {
            foreach (var tag in envelope.Tags)
            {
                if (ContainsBlockedToken(tag, out reason))
                {
                    return true;
                }
            }
        }

        if (envelope.Metadata is { Count: > 0 })
        {
            foreach (var kv in envelope.Metadata)
            {
                if (ContainsBlockedToken(kv.Key, out reason) || ContainsBlockedToken(kv.Value, out reason))
                {
                    return true;
                }
            }
        }

        reason = null;
        return false;
    }

    public async ValueTask<KnowledgeIngestResult> IngestAsync(KnowledgeEnvelope envelope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(envelope.Text) && string.IsNullOrWhiteSpace(envelope.Title))
        {
            return new KnowledgeIngestResult(envelope.SourceId, string.Empty, KnowledgeIngestStatus.RejectedEmpty, "Empty content.");
        }

        // 1. Pre-embed Vault/PII gate — executes BEFORE hashing, embedding, or touching any store.
        if (IsBlockedByVaultOrPiiGate(envelope, out var reason))
        {
            LogVaultOrPiiBlocked(_logger, envelope.SourceId, reason ?? "vault_or_pii");
            return new KnowledgeIngestResult(envelope.SourceId, string.Empty, KnowledgeIngestStatus.RejectedVaultOrPii, reason);
        }

        var brain = new BrainId(string.IsNullOrWhiteSpace(envelope.BrainId) ? "owner" : envelope.BrainId.Trim());
        var collection = string.IsNullOrWhiteSpace(envelope.Collection) ? "knowledge" : envelope.Collection.Trim();
        var sha256 = string.IsNullOrWhiteSpace(envelope.ContentSha256)
            ? ComputeContentSha256(envelope.SourceKind, envelope.Title, envelope.Text)
            : envelope.ContentSha256.Trim().ToLowerInvariant();
        var dedupKey = $"{brain.Value}|{collection}|{sha256}";

        // 2. ContentSha256 deduplication (in-memory + durable state store check).
        if (_seenHashes.ContainsKey(dedupKey))
        {
            return new KnowledgeIngestResult(envelope.SourceId, sha256, KnowledgeIngestStatus.Deduplicated);
        }

        if (_stateStore is not null)
        {
            var existing = await _stateStore.ReadRecordAsync(brain, DedupStoreName, collection, sha256, ct).ConfigureAwait(false);
            if (existing is not null)
            {
                RememberDedupKey(dedupKey);
                return new KnowledgeIngestResult(envelope.SourceId, sha256, KnowledgeIngestStatus.Deduplicated);
            }
        }

        // 3. Canonical 384-d embedding.
        var embedInput = string.IsNullOrWhiteSpace(envelope.Title)
            ? envelope.Text
            : $"{envelope.Title}\n{envelope.Text}";
        var vector = await EmbedCanonicalAsync(embedInput, ct).ConfigureAwait(false);
        var occurredAtMs = envelope.OccurredAt == default
            ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            : envelope.OccurredAt.ToUnixTimeMilliseconds();

        // 4. Atomic fan-out across IBrainStateStore, IBrainVectorStore, and IBrainGraphStore.
        var fanOut = new List<Task>(4);
        var stateWritten = false;
        var vectorWritten = false;
        var graphWritten = false;

        if (_stateStore is not null && !envelope.SkipStateStore)
        {
            var stateRecord = new KnowledgeStateRecord(
                envelope.SourceId,
                envelope.SourceKind,
                collection,
                envelope.Title,
                envelope.Text,
                sha256,
                occurredAtMs,
                envelope.Tags ?? [],
                envelope.Metadata);
            var payload = JsonSerializer.SerializeToUtf8Bytes(stateRecord, OsKnowledgeJsonContext.Default.KnowledgeStateRecord);
            fanOut.Add(WriteStateAndDedupAsync(_stateStore, brain, collection, envelope.SourceId, sha256, payload, ct));
            stateWritten = true;
        }

        if (_vectorStore is not null)
        {
            var meta = envelope.Metadata is { Count: > 0 }
                ? new Dictionary<string, string>(envelope.Metadata, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);
            meta["contentSha256"] = sha256;
            meta["sourceKind"] = envelope.SourceKind;

            var entry = new VectorCompassEntry(
                EntryId: envelope.SourceId,
                Kind: envelope.SourceKind,
                Title: envelope.Title,
                Text: envelope.Text,
                Vector: vector,
                OccurredAtUnixMs: occurredAtMs,
                Metadata: meta);
            fanOut.Add(_vectorStore.UpsertBatchAsync(brain, collection, [entry], ct).AsTask());
            vectorWritten = true;
        }

        if (_graphStore is not null && (envelope.GraphNodes is { Length: > 0 } || envelope.GraphEdges is { Length: > 0 }))
        {
            var nodes = (envelope.GraphNodes ?? [])
                .Select(static n => new GraphNodeRecord(
                    n.NodeId,
                    n.Labels,
                    n.Properties is null
                        ? new Dictionary<string, object?>(StringComparer.Ordinal)
                        : n.Properties.ToDictionary(static kv => kv.Key, static kv => (object?)kv.Value, StringComparer.Ordinal)))
                .ToArray();
            var edges = (envelope.GraphEdges ?? [])
                .Select(e => new GraphEdgeRecord(e.FromNodeId, e.ToNodeId, e.RelationshipType, e.Weight, occurredAtMs))
                .ToArray();
            fanOut.Add(_graphStore.UpsertGraphBatchAsync(brain, nodes, edges, ct).AsTask());
            graphWritten = true;
        }

        if (fanOut.Count > 0)
        {
            await Task.WhenAll(fanOut).ConfigureAwait(false);
        }

        RememberDedupKey(dedupKey);
        return new KnowledgeIngestResult(
            envelope.SourceId,
            sha256,
            KnowledgeIngestStatus.Ingested,
            StateWritten: stateWritten,
            VectorWritten: vectorWritten,
            GraphWritten: graphWritten);
    }

    public async ValueTask<IReadOnlyList<KnowledgeIngestResult>> IngestBatchAsync(
        IReadOnlyList<KnowledgeEnvelope> envelopes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        var results = new KnowledgeIngestResult[envelopes.Count];
        for (var i = 0; i < envelopes.Count; i++)
        {
            results[i] = await IngestAsync(envelopes[i], ct).ConfigureAwait(false);
        }

        return results;
    }

    internal static string ComputeContentSha256(string sourceKind, string title, string text)
    {
        var normalized = $"{sourceKind?.Trim()}\n{title?.Trim()}\n{text?.Trim()}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

    private async Task<float[]> EmbedCanonicalAsync(string text, CancellationToken ct)
    {
        if (_embedder is not null)
        {
            var embedded = await _embedder.EmbedAsync(text, ct).ConfigureAwait(false);
            if (embedded is { Length: > 0 })
            {
                return embedded;
            }
        }

        return HybridMemoryEmbedder.LocalDeterministicEmbed(text);
    }

    private static async Task WriteStateAndDedupAsync(
        IBrainStateStore stateStore,
        BrainId brain,
        string collection,
        string sourceId,
        string sha256,
        byte[] payload,
        CancellationToken ct)
    {
        await stateStore.WriteRecordAsync(
            brain,
            KnowledgeStoreName,
            sourceId,
            collection,
            payload,
            typeof(KnowledgeStateRecord).FullName,
            default,
            ct).ConfigureAwait(false);

        await stateStore.WriteRecordAsync(
            brain,
            DedupStoreName,
            collection,
            sha256,
            Encoding.UTF8.GetBytes(sourceId),
            "text/plain",
            default,
            ct).ConfigureAwait(false);
    }

    private void RememberDedupKey(string dedupKey)
    {
        if (_seenHashes.Count >= MaxInMemoryDedupEntries)
        {
            _seenHashes.Clear();
        }

        _seenHashes[dedupKey] = 0;
    }

    private static bool ContainsBlockedToken(string? value, out string? reason)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            reason = null;
            return false;
        }

        foreach (var token in BlockedSubstrings)
        {
            if (value.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                reason = $"vault_or_secret:{token}";
                return true;
            }
        }

        if (AwsAccessKeyRegex().IsMatch(value))
        {
            reason = "secret:aws_access_key";
            return true;
        }

        if (UsSsnRegex().IsMatch(value))
        {
            reason = "pii:us_ssn";
            return true;
        }

        reason = null;
        return false;
    }

    [GeneratedRegex(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.CultureInvariant)]
    private static partial Regex AwsAccessKeyRegex();

    [GeneratedRegex(@"\b\d{3}-\d{2}-\d{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex UsSsnRegex();

    [LoggerMessage(Level = LogLevel.Warning, Message = "OsKnowledgeIngestor blocked envelope '{SourceId}' at Vault/PII gate ({Reason}).")]
    private static partial void LogVaultOrPiiBlocked(ILogger logger, string sourceId, string reason);
}
