using System.Buffers;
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
    string SourceId, string SourceKind, string Collection, string Title, string Text,
    string ContentSha256, long OccurredAtUnixMs, string[] Tags, Dictionary<string, string>? Metadata);

internal sealed partial class OsKnowledgeIngestor : IOsKnowledgeIngestor
{
    private const string KnowledgeStoreName = "knowledge";
    private const string DedupStoreName = "knowledge-dedup";
    private const int MaxInMemoryDedupEntries = 16_384;

    private static readonly string[] BlockedSubstrings =
    [
        "pin-vault", "pinvault://", "pin-vault4", "vault-pin-vault", "op://", "bw://",
        "BEGIN PRIVATE KEY", "BEGIN RSA PRIVATE KEY", "BEGIN OPENSSH PRIVATE KEY", "BEGIN EC PRIVATE KEY",
        "sk-ant-", "sk-proj-", "ghp_", "gho_", "AIzaSy", "xoxb-", "xoxp-",
    ];

    private static readonly SearchValues<string> BlockedTokenValues = SearchValues.Create(BlockedSubstrings, StringComparison.OrdinalIgnoreCase);

    private readonly IBrainStateStore? _stateStore;
    private readonly IBrainVectorStore? _vectorStore;
    private readonly IBrainGraphStore? _graphStore;
    private readonly IMemoryEmbedder? _embedder;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, byte> _seenHashes = new(StringComparer.Ordinal);

    public OsKnowledgeIngestor(
        IBrainStateStore? stateStore = null, IBrainVectorStore? vectorStore = null, IBrainGraphStore? graphStore = null,
        IMemoryEmbedder? embedder = null, ILogger<OsKnowledgeIngestor>? logger = null)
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
        if (ContainsBlockedToken(envelope.SourceId, out reason) || ContainsBlockedToken(envelope.Title, out reason) || ContainsBlockedToken(envelope.Text, out reason))
        {
            return true;
        }
        foreach (var tag in envelope.Tags ?? [])
        {
            if (ContainsBlockedToken(tag, out reason)) { return true; }
        }
        foreach (var kv in envelope.Metadata ?? [])
        {
            if (ContainsBlockedToken(kv.Key, out reason) || ContainsBlockedToken(kv.Value, out reason)) { return true; }
        }

        reason = null;
        return false;
    }

    public async ValueTask<KnowledgeIngestResult> IngestAsync(KnowledgeEnvelope envelope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(envelope.Text) && string.IsNullOrWhiteSpace(envelope.Title)) { return new KnowledgeIngestResult(envelope.SourceId, string.Empty, KnowledgeIngestStatus.RejectedEmpty, "Empty content."); }
        if (IsBlockedByVaultOrPiiGate(envelope, out var reason))
        {
            LogVaultOrPiiBlocked(_logger, envelope.SourceId, reason ?? "vault_or_pii");
            return new KnowledgeIngestResult(envelope.SourceId, string.Empty, KnowledgeIngestStatus.RejectedVaultOrPii, reason);
        }

        var brain = new BrainId(string.IsNullOrWhiteSpace(envelope.BrainId) ? "owner" : envelope.BrainId.Trim());
        var collection = string.IsNullOrWhiteSpace(envelope.Collection) ? "knowledge" : envelope.Collection.Trim();
        var sha256 = string.IsNullOrWhiteSpace(envelope.ContentSha256) ? ComputeContentSha256(envelope.SourceKind, envelope.Title, envelope.Text) : envelope.ContentSha256.Trim().ToLowerInvariant();
        var dedupKey = $"{brain.Value}|{collection}|{sha256}";
        if (await IsDuplicateAsync(brain, collection, sha256, dedupKey, ct).ConfigureAwait(false)) { return new KnowledgeIngestResult(envelope.SourceId, sha256, KnowledgeIngestStatus.Deduplicated); }

        var vector = await EmbedCanonicalAsync(string.IsNullOrWhiteSpace(envelope.Title) ? envelope.Text : $"{envelope.Title}\n{envelope.Text}", ct).ConfigureAwait(false);
        var (stateWritten, vectorWritten, graphWritten) = await FanOutWriteAsync(envelope, brain, collection, sha256, vector, ct).ConfigureAwait(false);
        RememberDedupKey(dedupKey);
        return new KnowledgeIngestResult(envelope.SourceId, sha256, KnowledgeIngestStatus.Ingested, StateWritten: stateWritten, VectorWritten: vectorWritten, GraphWritten: graphWritten);
    }

    public async ValueTask<IReadOnlyList<KnowledgeIngestResult>> IngestBatchAsync(IReadOnlyList<KnowledgeEnvelope> envelopes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        var results = new KnowledgeIngestResult[envelopes.Count];
        for (var i = 0; i < envelopes.Count; i++) { results[i] = await IngestAsync(envelopes[i], ct).ConfigureAwait(false); }
        return results;
    }

    internal static string ComputeContentSha256(string sourceKind, string title, string text)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{sourceKind?.Trim()}\n{title?.Trim()}\n{text?.Trim()}")));

    private async Task<bool> IsDuplicateAsync(BrainId brain, string collection, string sha256, string dedupKey, CancellationToken ct)
    {
        if (_seenHashes.ContainsKey(dedupKey)) { return true; }
        if (_stateStore is null) { return false; }
        if (await _stateStore.ReadRecordAsync(brain, DedupStoreName, collection, sha256, ct).ConfigureAwait(false) is null) { return false; }
        RememberDedupKey(dedupKey);
        return true;
    }

    private async Task<(bool StateWritten, bool VectorWritten, bool GraphWritten)> FanOutWriteAsync(
        KnowledgeEnvelope envelope, BrainId brain, string collection, string sha256, float[] vector, CancellationToken ct)
    {
        var occurredAtMs = envelope.OccurredAt == default ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : envelope.OccurredAt.ToUnixTimeMilliseconds();
        var fanOut = new List<Task>(4);
        var stateWritten = QueueStateWrite(fanOut, envelope, brain, collection, sha256, occurredAtMs, ct);
        var vectorWritten = QueueVectorWrite(fanOut, envelope, brain, collection, sha256, vector, occurredAtMs, ct);
        var graphWritten = QueueGraphWrite(fanOut, envelope, brain, occurredAtMs, ct);
        if (fanOut.Count > 0) { await Task.WhenAll(fanOut).ConfigureAwait(false); }
        return (stateWritten, vectorWritten, graphWritten);
    }

    private bool QueueStateWrite(List<Task> fanOut, KnowledgeEnvelope envelope, BrainId brain, string collection, string sha256, long occurredAtMs, CancellationToken ct)
    {
        if (_stateStore is null || envelope.SkipStateStore) { return false; }
        var stateRecord = new KnowledgeStateRecord(envelope.SourceId, envelope.SourceKind, collection, envelope.Title, envelope.Text, sha256, occurredAtMs, envelope.Tags ?? [], envelope.Metadata);
        var payload = JsonSerializer.SerializeToUtf8Bytes(stateRecord, OsKnowledgeJsonContext.Default.KnowledgeStateRecord);
        fanOut.Add(WriteStateAndDedupAsync(_stateStore, brain, collection, envelope.SourceId, sha256, payload, ct));
        return true;
    }

    private bool QueueVectorWrite(List<Task> fanOut, KnowledgeEnvelope envelope, BrainId brain, string collection, string sha256, float[] vector, long occurredAtMs, CancellationToken ct)
    {
        if (_vectorStore is null) { return false; }
        var meta = envelope.Metadata is { Count: > 0 } ? new Dictionary<string, string>(envelope.Metadata, StringComparer.Ordinal) : new Dictionary<string, string>(StringComparer.Ordinal);
        meta["contentSha256"] = sha256;
        meta["sourceKind"] = envelope.SourceKind;
        var entry = new VectorCompassEntry(envelope.SourceId, envelope.SourceKind, envelope.Title, envelope.Text, vector, occurredAtMs, meta);
        fanOut.Add(_vectorStore.UpsertBatchAsync(brain, collection, [entry], ct).AsTask());
        return true;
    }

    private bool QueueGraphWrite(List<Task> fanOut, KnowledgeEnvelope envelope, BrainId brain, long occurredAtMs, CancellationToken ct)
    {
        if (_graphStore is null || (envelope.GraphNodes is not { Length: > 0 } && envelope.GraphEdges is not { Length: > 0 })) { return false; }
        var nodes = (envelope.GraphNodes ?? []).Select(static n => new GraphNodeRecord(n.NodeId, n.Labels,
            n.Properties is null ? new Dictionary<string, object?>(StringComparer.Ordinal) : n.Properties.ToDictionary(static kv => kv.Key, static kv => (object?)kv.Value, StringComparer.Ordinal))).ToArray();
        var edges = (envelope.GraphEdges ?? []).Select(e => new GraphEdgeRecord(e.FromNodeId, e.ToNodeId, e.RelationshipType, e.Weight, occurredAtMs)).ToArray();
        fanOut.Add(_graphStore.UpsertGraphBatchAsync(brain, nodes, edges, ct).AsTask());
        return true;
    }

    private async Task<float[]> EmbedCanonicalAsync(string text, CancellationToken ct)
    {
        if (_embedder is not null && await _embedder.EmbedAsync(text, ct).ConfigureAwait(false) is { Length: > 0 } embedded)
        {
            return embedded;
        }
        return HybridMemoryEmbedder.LocalDeterministicEmbed(text);
    }

    private static async Task WriteStateAndDedupAsync(IBrainStateStore stateStore, BrainId brain, string collection, string sourceId, string sha256, byte[] payload, CancellationToken ct)
    {
        await stateStore.WriteRecordAsync(brain, KnowledgeStoreName, sourceId, collection, payload, typeof(KnowledgeStateRecord).FullName, default, ct).ConfigureAwait(false);
        await stateStore.WriteRecordAsync(brain, DedupStoreName, collection, sha256, Encoding.UTF8.GetBytes(sourceId), "text/plain", default, ct).ConfigureAwait(false);
    }

    private void RememberDedupKey(string dedupKey)
    {
        if (_seenHashes.Count >= MaxInMemoryDedupEntries) { _seenHashes.Clear(); }
        _seenHashes[dedupKey] = 0;
    }

    private static bool ContainsBlockedToken(string? value, out string? reason)
    {
        if (string.IsNullOrWhiteSpace(value)) { reason = null; return false; }

        if (value.AsSpan().ContainsAny(BlockedTokenValues))
        {
            foreach (var token in BlockedSubstrings)
            {
                if (value.Contains(token, StringComparison.OrdinalIgnoreCase)) { reason = $"vault_or_secret:{token}"; return true; }
            }
        }
        if (AwsAccessKeyRegex().IsMatch(value)) { reason = "secret:aws_access_key"; return true; }
        if (UsSsnRegex().IsMatch(value)) { reason = "pii:us_ssn"; return true; }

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
