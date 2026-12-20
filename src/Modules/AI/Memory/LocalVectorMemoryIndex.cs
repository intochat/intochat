using System.Collections.Concurrent;
using System.Numerics.Tensors;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Contracts.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed partial class LocalHybridVectorMemoryIndex : IVectorMemoryIndex
{
    internal const double DenseWeight = ReciprocalRankFusion.DenseWeight;
    internal const double LexicalWeight = ReciprocalRankFusion.LexicalWeight;
    internal const double MinHybridScore = ReciprocalRankFusion.MinHybridScore;
    internal const int RrfK = ReciprocalRankFusion.RrfK;
    internal static readonly VectorTag DefaultVectorTag = LocalVectorIndexHelpers.DefaultVectorTag;

    private readonly string? _legacyRootDirectory;
    private readonly IBrainVectorStore _vectorStore;
    private readonly IMemoryEmbedder? _embedder;
    private readonly ProcrustesCompassAligner _aligner;
    private readonly VectorTag _expectedTag;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, byte> _migratedBrains = new(StringComparer.Ordinal);

    public LocalHybridVectorMemoryIndex(string? rootDirectory = null, ILogger<LocalHybridVectorMemoryIndex>? logger = null)
        : this(rootDirectory, embedder: null, vectorStore: null, aligner: null, custody: null, logger: logger)
    {
    }

    internal LocalHybridVectorMemoryIndex(string? rootDirectory, IMemoryEmbedder? embedder, ILogger<LocalHybridVectorMemoryIndex>? logger = null)
        : this(rootDirectory, embedder, vectorStore: null, aligner: null, custody: null, logger: logger)
    {
    }

    internal LocalHybridVectorMemoryIndex(
        string? rootDirectory,
        IMemoryEmbedder? embedder,
        IBrainVectorStore? vectorStore,
        ProcrustesCompassAligner? aligner = null,
        IMasterKeyCustody? custody = null,
        ILogger<LocalHybridVectorMemoryIndex>? logger = null)
    {
        _ = custody;
        _legacyRootDirectory = rootDirectory;
        _embedder = embedder;
        _aligner = aligner ?? new ProcrustesCompassAligner();
        _expectedTag = DefaultVectorTag with { Dimensions = _aligner.TargetDimensions, Representation = $"aligned-{_aligner.TargetDimensions}" };
        _logger = (ILogger?)logger ?? NullLogger<LocalHybridVectorMemoryIndex>.Instance;
        _vectorStore = vectorStore ?? new InMemoryBrainVectorStore(_aligner);
    }

    public IBrainVectorStore BackingStore => _vectorStore;

    internal static IReadOnlyList<(T Item, double Score)> FuseByReciprocalRank<T>(IReadOnlyList<(T Item, double Dense, double Lexical)> candidates)
        => ReciprocalRankFusion.Fuse(candidates);

    internal static SimdSlabHit[] ScoreWithSimdSlab(IReadOnlyList<VectorMemoryDocument> documents, ReadOnlySpan<float> queryVector, VectorTag queryTag, int topK = 10)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(queryTag);
        if (queryVector.Length != queryTag.Dimensions)
        {
            throw new InvalidOperationException($"VectorTag Dimensions mismatch: expected {queryTag.Dimensions}, got {queryVector.Length}.");
        }

        var slab = new SimdOutcomeSlab(queryTag, Math.Max(8, documents.Count));
        foreach (var doc in documents)
        {
            if (doc.DenseVector is not { Length: > 0 } vec) { continue; }
            if (doc.Tag is not null) { queryTag.EnsureCompatible(doc.Tag); }
            slab.Add(vec, doc.Id, outcomeScore: 1.0, doc.Tag ?? queryTag);
        }

        return slab.ScoreTopK(queryVector, topK, queryTag);
    }

    internal static float SimdCosine(ReadOnlySpan<float> left, ReadOnlySpan<float> right, VectorTag? leftTag = null, VectorTag? rightTag = null)
    {
        if (leftTag is not null && rightTag is not null) { leftTag.EnsureCompatible(rightTag); }
        if (left.Length != right.Length) { throw new InvalidOperationException($"VectorTag Dimensions mismatch: {left.Length} vs {right.Length}."); }
        return left.IsEmpty ? 0f : TensorPrimitives.CosineSimilarity(left, right);
    }

    internal static HashSet<string> TokenizeBilingual(string? text) => LocalVectorIndexHelpers.TokenizeBilingual(text);

    internal static double ScoreLexical(HashSet<string> queryTokens, string title, string text) => LocalVectorIndexHelpers.ScoreLexical(queryTokens, title, text);

    internal static string[]? ParseParticipantsMeta(string? raw, ILogger? logger = null) => LocalVectorIndexHelpers.ParseParticipantsMeta(raw, logger);

    internal static void PopulateOptionalMetadata(Dictionary<string, string> target, VectorMemoryDocument doc) => LocalVectorIndexHelpers.PopulateOptionalMetadata(target, doc);

    internal async Task<PersonalMemoryHit[]> SearchWithTagAsync(string brainId, PersonalMemorySearchRequest request, VectorTag queryTag, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(queryTag);
        _expectedTag.EnsureCompatible(queryTag);
        return await SearchAsync(brainId, request, ct).ConfigureAwait(false);
    }

    public async Task UpsertAsync(string brainId, string collection, VectorMemoryDocument document, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(document);

        if (document.Tag is not null) { _expectedTag.EnsureCompatible(document.Tag); }
        await EnsureLegacyMigratedAsync(brainId, ct).ConfigureAwait(false);
        var enriched = (await EmbedMissingAsync(_embedder, [document], _aligner, ct).ConfigureAwait(false))[0];
        if (enriched.Tag is null) { enriched = enriched with { Tag = _expectedTag }; }
        await _vectorStore.UpsertBatchAsync(new BrainId(brainId), collection, [LocalVectorIndexHelpers.ToCompassEntry(enriched)], ct).ConfigureAwait(false);
    }

    public async Task UpsertBatchAsync(BrainId brain, string collection, IReadOnlyList<VectorMemoryDocument> documents, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Count == 0) { return; }

        foreach (var doc in documents) { if (doc.Tag is not null) { _expectedTag.EnsureCompatible(doc.Tag); } }
        await EnsureLegacyMigratedAsync(brain.Value, ct).ConfigureAwait(false);
        var enriched = await EmbedMissingAsync(_embedder, documents, _aligner, ct).ConfigureAwait(false);
        for (var i = 0; i < enriched.Length; i++)
        {
            if (enriched[i].Tag is null) { enriched[i] = enriched[i] with { Tag = _expectedTag }; }
        }

        await _vectorStore.UpsertBatchAsync(brain, collection, enriched.Select(LocalVectorIndexHelpers.ToCompassEntry).ToArray(), ct).ConfigureAwait(false);
    }

    internal static async Task<VectorMemoryDocument[]> EmbedMissingAsync(
        IMemoryEmbedder? embedder, IReadOnlyList<VectorMemoryDocument> documents, ProcrustesCompassAligner? aligner, CancellationToken ct)
    {
        var proj = aligner ?? new ProcrustesCompassAligner();
        var missing = documents.Where(static d => d.DenseVector is not { Length: > 0 }).ToArray();
        var byDoc = new Dictionary<VectorMemoryDocument, float[]>(ReferenceEqualityComparer.Instance);
        if (missing.Length > 0)
        {
            var texts = missing.Select(static d => $"{d.Title} {d.Text}".Trim()).ToArray();
            var rawVectors = embedder is not null ? await embedder.EmbedBatchAsync(texts, ct).ConfigureAwait(false) : texts.Select(HybridMemoryEmbedder.LocalDeterministicEmbed).ToArray();
            for (var i = 0; i < missing.Length; i++) { byDoc[missing[i]] = proj.Project(modelId: null, rawVectors[i]); }
        }

        return [.. documents.Select(d => byDoc.TryGetValue(d, out var v) ? d with { DenseVector = v }
            : d.DenseVector is { Length: > 0 } existing && existing.Length != proj.TargetDimensions ? d with { DenseVector = proj.Project(null, existing) } : d)];
    }

    public async Task<PersonalMemoryHit[]> SearchAsync(string brainId, PersonalMemorySearchRequest request, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(request);
        using var activity = MemoryTelemetry.Source.StartActivity("memory.vector.local_search");
        activity?.SetTag("brain.id", brainId);
        await EnsureLegacyMigratedAsync(brainId, ct).ConfigureAwait(false);

        DateTimeOffset? from = DateTimeOffset.TryParse(request.FromIso, out var f) ? f : null;
        DateTimeOffset? to = DateTimeOffset.TryParse(request.ToIso, out var t) ? t : null;
        var limit = Math.Clamp(request.Limit, 1, 50);
        var queryVector = await EmbedQueryAsync(request.Query, ct).ConfigureAwait(false);
        var filter = new VectorCompassFilter(string.IsNullOrWhiteSpace(request.Kind) ? null : request.Kind, from?.ToUnixTimeMilliseconds(), to?.ToUnixTimeMilliseconds());
        var fetchLimit = !string.IsNullOrWhiteSpace(request.Project) || !string.IsNullOrWhiteSpace(request.Person) ? Math.Max(limit * 4, 64) : limit;

        var hits = await _vectorStore.SearchTopKAsync(new BrainId(brainId), null, queryVector, request.Query, filter, fetchLimit, ct).ConfigureAwait(false);
        var results = new List<PersonalMemoryHit>(Math.Min(hits.Count, limit));
        foreach (var hit in hits)
        {
            if (LocalVectorIndexHelpers.TryProjectHit(hit, request) is { } projected) { results.Add(projected); }
            if (results.Count >= limit) { break; }
        }

        activity?.SetTag("memory.hits_count", results.Count);
        return [.. results];
    }

    public async Task DeleteByMemoryIdAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (string.IsNullOrWhiteSpace(memoryId)) { return; }
        await EnsureLegacyMigratedAsync(brainId, ct).ConfigureAwait(false);
        await _vectorStore.InhibitEntryAsync(new BrainId(brainId), memoryId.Trim(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ct).ConfigureAwait(false);
    }

    internal async Task<IReadOnlyList<(string Collection, VectorMemoryDocument Document)>> ReadBrainDocumentsAsync(string brainId, CancellationToken ct = default)
    {
        await EnsureLegacyMigratedAsync(brainId, ct).ConfigureAwait(false);
        var hits = await _vectorStore.SearchTopKAsync(new BrainId(brainId), null, ReadOnlyMemory<float>.Empty, null, null, 4096, ct).ConfigureAwait(false);
        return [.. hits.Select(h => (h.Collection, new VectorMemoryDocument(
            h.EntryId, h.Kind, h.Title, h.Text,
            h.OccurredAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(h.OccurredAtUnixMs) : null,
            RecordingFileId: h.Metadata?.GetValueOrDefault("recordingFileId"), MeetingEventRef: h.Metadata?.GetValueOrDefault("meetingEventRef"),
            Participants: ParseParticipantsMeta(h.Metadata?.GetValueOrDefault("participants")), Project: h.Metadata?.GetValueOrDefault("project"),
            Language: h.Metadata?.GetValueOrDefault("language"), ConversationId: h.Metadata?.GetValueOrDefault("conversationId"),
            Speaker: h.Metadata?.GetValueOrDefault("speaker"), Trust: h.Metadata?.GetValueOrDefault("trust"),
            MemoryId: h.Metadata?.GetValueOrDefault("memoryId") ?? h.EntryId, Tag: LocalVectorIndexHelpers.ReconstructVectorTag(h.Metadata))))];
    }

    private async Task<float[]> EmbedQueryAsync(string? query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) { return []; }
        var rawVec = _embedder is not null ? await _embedder.EmbedAsync(query, ct).ConfigureAwait(false) : HybridMemoryEmbedder.LocalDeterministicEmbed(query);
        return _aligner.Project(modelId: null, rawVec);
    }

    private async ValueTask EnsureLegacyMigratedAsync(string brainId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_legacyRootDirectory) || !_migratedBrains.TryAdd(brainId, 1)) { return; }
        var safeBrain = string.Concat(brainId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        var legacyJsonl = Path.Combine(_legacyRootDirectory, safeBrain, "vectors.jsonl");
        if (!File.Exists(legacyJsonl)) { return; }

        var byCollection = await ReadLegacyRecordsAsync(legacyJsonl, brainId, ct).ConfigureAwait(false);
        var brain = new BrainId(brainId);
        foreach (var (col, docs) in byCollection)
        {
            var enriched = await EmbedMissingAsync(_embedder, docs, _aligner, ct).ConfigureAwait(false);
            await _vectorStore.UpsertBatchAsync(brain, col, enriched.Select(LocalVectorIndexHelpers.ToCompassEntry).ToArray(), ct).ConfigureAwait(false);
        }

        var migratedArchive = legacyJsonl + ".migrated";
        if (!File.Exists(migratedArchive)) { File.Move(legacyJsonl, migratedArchive); }
    }

    private async Task<Dictionary<string, List<VectorMemoryDocument>>> ReadLegacyRecordsAsync(string legacyJsonl, string brainId, CancellationToken ct)
    {
        var byCollection = new Dictionary<string, List<VectorMemoryDocument>>(StringComparer.Ordinal);
        foreach (var line in await File.ReadAllLinesAsync(legacyJsonl, Encoding.UTF8, ct).ConfigureAwait(false))
        {
            if (string.IsNullOrWhiteSpace(line)) { continue; }
            try
            {
                var rec = JsonSerializer.Deserialize(line, LocalVectorJsonContext.Default.PersistedVectorRecord);
                if (rec is null || !string.Equals(rec.BrainId, brainId, StringComparison.Ordinal)) { continue; }
                if (!byCollection.TryGetValue(rec.Collection, out var list)) { byCollection[rec.Collection] = list = []; }
                list.Add(rec.Document);
            }
            catch (JsonException ex) { LogSkippedMalformedVectorLine(_logger, ex, brainId); }
        }

        return byCollection;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped malformed vector JSONL line for brain '{BrainId}'")]
    private static partial void LogSkippedMalformedVectorLine(ILogger logger, Exception error, string brainId);
}
