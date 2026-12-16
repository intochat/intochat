using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics.Tensors;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Brain-partitioned hybrid vector + bilingual lexical memory index port
/// (backed by <see cref="IBrainVectorStore"/> / <see cref="SlabBrainVectorStore"/> locally, with optional Qdrant remote mirror).
/// </summary>
internal interface IVectorMemoryIndex
{
    const string EpisodicSummariesCollection = "brain_episodic_summaries";
    const string TranscriptChunksCollection = "brain_transcript_chunks";

    Task UpsertAsync(string brainId, string collection, VectorMemoryDocument document, CancellationToken ct = default);

    async Task UpsertBatchAsync(BrainId brain, string collection, IReadOnlyList<VectorMemoryDocument> documents, CancellationToken ct = default)
    {
        foreach (var document in documents)
        {
            await UpsertAsync(brain.Value, collection, document, ct).ConfigureAwait(false);
        }
    }

    Task<PersonalMemoryHit[]> SearchAsync(string brainId, PersonalMemorySearchRequest request, CancellationToken ct = default);

    Task DeleteByMemoryIdAsync(string brainId, string memoryId, CancellationToken ct = default)
        => Task.CompletedTask;
}

internal sealed record VectorMemoryDocument(
    string Id,
    string Kind,
    string Title,
    string Text,
    DateTimeOffset? OccurredAt,
    float[]? DenseVector = null,
    string? RecordingFileId = null,
    string? MeetingEventRef = null,
    string[]? Participants = null,
    string? Project = null,
    string? Language = null,
    string? ConversationId = null,
    string? Speaker = null,
    string? Trust = null,
    string? MemoryId = null,
    VectorTag? Tag = null);

internal sealed record PersistedVectorRecord(
    string BrainId,
    string Collection,
    VectorMemoryDocument Document);

/// <summary>
/// Unified local hybrid BM25/lexical + SIMD cosine vector index delegating all storage, AEAD sealing,
/// append-WAL durability, and non-destructive inhibitory forgetting directly to <see cref="IBrainVectorStore"/>
/// (<see cref="SlabBrainVectorStore"/>) so personal memory, Venn System-1, and Graph B Resonance share one canonical 384-d vector slab.
/// Automatically migrates any pre-existing legacy <c>vectors.jsonl</c> file on first brain access.
/// </summary>
internal sealed partial class LocalHybridVectorMemoryIndex : IVectorMemoryIndex
{
    // Authoritative hybrid weights live in the pure VectorRankFusion policy. They are forwarded here so
    // existing internal references stay valid while keeping a single source of truth (no duplicated magic numbers).
    internal const double DenseWeight = VectorRankFusion.DenseWeight;
    internal const double LexicalWeight = VectorRankFusion.LexicalWeight;
    internal const double MinHybridScore = VectorRankFusion.MinHybridScore;
    internal const int RrfK = VectorRankFusion.RrfK;

    /// <summary>
    /// Delegates Reciprocal Rank Fusion of dense + lexical ranked candidates to the pure, stateless
    /// <see cref="VectorRankFusion"/> policy (deterministic, reorder-stable tie-breaks).
    /// </summary>
    internal static IReadOnlyList<(T Item, double Score)> FuseByReciprocalRank<T>(
        IReadOnlyList<(T Item, double Dense, double Lexical)> candidates)
        => VectorRankFusion.Fuse(candidates);

    private readonly string? _legacyRootDirectory;
    private readonly IBrainVectorStore _vectorStore;
    private readonly IMemoryEmbedder? _embedder;
    private readonly ProcrustesCompassAligner _aligner;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, byte> _migratedBrains = new(StringComparer.Ordinal);

    public LocalHybridVectorMemoryIndex(string? rootDirectory = null, ILogger<LocalHybridVectorMemoryIndex>? logger = null)
        : this(rootDirectory, embedder: null, vectorStore: null, aligner: null, custody: null, logger: logger)
    {
    }

    internal LocalHybridVectorMemoryIndex(
        string? rootDirectory,
        IMemoryEmbedder? embedder,
        ILogger<LocalHybridVectorMemoryIndex>? logger = null)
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
        _legacyRootDirectory = rootDirectory;
        _embedder = embedder;
        _aligner = aligner ?? new ProcrustesCompassAligner();
        _logger = (ILogger?)logger ?? NullLogger<LocalHybridVectorMemoryIndex>.Instance;

        _vectorStore = vectorStore is not null
            ? vectorStore
            : string.IsNullOrWhiteSpace(rootDirectory)
                ? new SlabBrainVectorStore(
                    new SovereignHome(
                        SovereignPersistenceMode.PortableAmnesic,
                        Path.Combine(Path.GetTempPath(), "intochat-amnesic-vec-" + Guid.NewGuid().ToString("N")),
                        IsInMemory: true,
                        MasterKeyCustodyKind.EphemeralRam))
                : new SlabBrainVectorStore(
                    new SovereignHome(
                        SovereignPersistenceMode.InstalledMainOs,
                        rootDirectory,
                        IsInMemory: false,
                        MasterKeyCustodyKind.Tpm),
                    custody);
    }

    internal static readonly VectorTag DefaultVectorTag = new(
        Encoder: "procrustes-384",
        ReaderRevision: 1,
        Representation: "aligned-384",
        Dimensions: ProcrustesCompassAligner.CanonicalDimensions,
        Fields: ["title", "text"]);

    /// <summary>
    /// Scores a batch of <see cref="VectorMemoryDocument"/> instances against <paramref name="queryVector"/>
    /// using contiguous <see cref="SimdOutcomeSlab"/> and <see cref="TensorPrimitives.CosineSimilarity"/>,
    /// enforcing hard rejection on any mismatched <see cref="VectorTag"/> (<c>ReaderRevision</c>,
    /// <c>Representation</c>, or <c>Dimensions</c>).
    /// </summary>
    internal static SimdSlabHit[] ScoreWithSimdSlab(
        IReadOnlyList<VectorMemoryDocument> documents,
        ReadOnlySpan<float> queryVector,
        VectorTag queryTag,
        int topK = 10)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(queryTag);

        if (queryVector.Length != queryTag.Dimensions)
        {
            throw new InvalidOperationException(
                $"VectorTag Dimensions mismatch: expected {queryTag.Dimensions}, got {queryVector.Length}.");
        }

        var slab = new SimdOutcomeSlab(queryTag, Math.Max(8, documents.Count));
        foreach (var doc in documents)
        {
            if (doc.DenseVector is not { Length: > 0 } vec)
            {
                continue;
            }

            if (doc.Tag is not null)
            {
                queryTag.EnsureCompatible(doc.Tag);
            }

            slab.Add(vec, doc.Id, outcomeScore: 1.0, doc.Tag ?? queryTag);
        }

        return slab.ScoreTopK(queryVector, topK, queryTag);
    }

    internal static float SimdCosine(ReadOnlySpan<float> left, ReadOnlySpan<float> right, VectorTag? leftTag = null, VectorTag? rightTag = null)
    {
        if (leftTag is not null && rightTag is not null)
        {
            leftTag.EnsureCompatible(rightTag);
        }

        if (left.Length != right.Length)
        {
            throw new InvalidOperationException($"VectorTag Dimensions mismatch: {left.Length} vs {right.Length}.");
        }

        return left.IsEmpty ? 0f : TensorPrimitives.CosineSimilarity(left, right);
    }

    internal async Task<PersonalMemoryHit[]> SearchWithTagAsync(
        string brainId,
        PersonalMemorySearchRequest request,
        VectorTag queryTag,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(queryTag);
        var expectedTag = DefaultVectorTag with { Dimensions = _aligner.TargetDimensions, Representation = $"aligned-{_aligner.TargetDimensions}" };
        expectedTag.EnsureCompatible(queryTag);
        return await SearchAsync(brainId, request, ct).ConfigureAwait(false);
    }

    public IBrainVectorStore BackingStore => _vectorStore;

    public async Task UpsertAsync(string brainId, string collection, VectorMemoryDocument document, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(document);

        var expectedTag = DefaultVectorTag with
        {
            Dimensions = _aligner.TargetDimensions,
            Representation = $"aligned-{_aligner.TargetDimensions}",
        };
        if (document.Tag is not null)
        {
            expectedTag.EnsureCompatible(document.Tag);
        }

        await EnsureLegacyMigratedAsync(brainId, ct).ConfigureAwait(false);
        var enriched = (await EmbedMissingAsync(_embedder, [document], _aligner, ct).ConfigureAwait(false))[0];
        if (enriched.Tag is null)
        {
            enriched = enriched with { Tag = expectedTag };
        }
        await _vectorStore.UpsertBatchAsync(
            new BrainId(brainId),
            collection,
            [ToCompassEntry(enriched)],
            ct).ConfigureAwait(false);
    }

    public async Task UpsertBatchAsync(BrainId brain, string collection, IReadOnlyList<VectorMemoryDocument> documents, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Count == 0) { return; }

        var expectedTag = DefaultVectorTag with
        {
            Dimensions = _aligner.TargetDimensions,
            Representation = $"aligned-{_aligner.TargetDimensions}",
        };
        foreach (var document in documents)
        {
            if (document.Tag is not null)
            {
                expectedTag.EnsureCompatible(document.Tag);
            }
        }

        await EnsureLegacyMigratedAsync(brain.Value, ct).ConfigureAwait(false);
        var enriched = await EmbedMissingAsync(_embedder, documents, _aligner, ct).ConfigureAwait(false);
        for (var i = 0; i < enriched.Length; i++)
        {
            if (enriched[i].Tag is null)
            {
                enriched[i] = enriched[i] with { Tag = expectedTag };
            }
        }

        var batch = enriched.Select(ToCompassEntry).ToArray();
        await _vectorStore.UpsertBatchAsync(brain, collection, batch, ct).ConfigureAwait(false);
    }

    internal static async Task<VectorMemoryDocument[]> EmbedMissingAsync(
        IMemoryEmbedder? embedder,
        IReadOnlyList<VectorMemoryDocument> documents,
        ProcrustesCompassAligner? aligner,
        CancellationToken ct)
    {
        var proj = aligner ?? new ProcrustesCompassAligner();
        var missing = documents.Where(static d => d.DenseVector is not { Length: > 0 }).ToArray();
        var byDoc = new Dictionary<VectorMemoryDocument, float[]>(ReferenceEqualityComparer.Instance);

        if (missing.Length > 0)
        {
            var texts = missing.Select(static d => $"{d.Title} {d.Text}".Trim()).ToArray();
            var rawVectors = embedder is not null
                ? await embedder.EmbedBatchAsync(texts, ct).ConfigureAwait(false)
                : texts.Select(HybridMemoryEmbedder.LocalDeterministicEmbed).ToArray();
            for (var i = 0; i < missing.Length; i++)
            {
                byDoc[missing[i]] = proj.Project(modelId: null, rawVectors[i]);
            }
        }

        return [.. documents.Select(d =>
        {
            if (byDoc.TryGetValue(d, out var v))
            {
                return d with { DenseVector = v };
            }

            if (d.DenseVector is { Length: > 0 } existing && existing.Length != proj.TargetDimensions)
            {
                return d with { DenseVector = proj.Project(modelId: null, existing) };
            }

            return d;
        })];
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

        float[] queryVector = [];
        if (!string.IsNullOrWhiteSpace(request.Query))
        {
            var rawVec = _embedder is not null
                ? await _embedder.EmbedAsync(request.Query, ct).ConfigureAwait(false)
                : HybridMemoryEmbedder.LocalDeterministicEmbed(request.Query);
            queryVector = _aligner.Project(modelId: null, rawVec);
        }

        var filter = new VectorCompassFilter(
            Kind: string.IsNullOrWhiteSpace(request.Kind) ? null : request.Kind,
            FromUnixMs: from?.ToUnixTimeMilliseconds(),
            ToUnixMs: to?.ToUnixTimeMilliseconds());

        // Over-fetch slightly when secondary metadata filters (Project / Person) are requested
        var fetchLimit = (!string.IsNullOrWhiteSpace(request.Project) || !string.IsNullOrWhiteSpace(request.Person))
            ? Math.Max(limit * 4, 64)
            : limit;

        var hits = await _vectorStore.SearchTopKAsync(
            new BrainId(brainId),
            collection: null,
            queryVector,
            request.Query,
            filter,
            fetchLimit,
            ct).ConfigureAwait(false);

        var results = new List<PersonalMemoryHit>(Math.Min(hits.Count, limit));
        foreach (var hit in hits)
        {
            var meta = hit.Metadata;
            if (!string.IsNullOrWhiteSpace(request.Project))
            {
                var proj = meta?.GetValueOrDefault("project");
                if (!string.Equals(proj, request.Project, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            var participants = ParseParticipantsMeta(meta?.GetValueOrDefault("participants"));
            if (!string.IsNullOrWhiteSpace(request.Person)
                && (participants is null || !participants.Any(p => p.Contains(request.Person, StringComparison.OrdinalIgnoreCase))))
            {
                continue;
            }

            var snippet = hit.Text.Length <= 240 ? hit.Text : hit.Text[..240] + "…";
            var occurredAt = hit.OccurredAtUnixMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(hit.OccurredAtUnixMs)
                : (DateTimeOffset?)null;

            results.Add(new PersonalMemoryHit(
                Id: hit.EntryId,
                Collection: hit.Collection,
                Kind: hit.Kind,
                Title: hit.Title,
                Snippet: snippet,
                Score: hit.Score,
                OccurredAt: occurredAt,
                RecordingFileId: meta?.GetValueOrDefault("recordingFileId"),
                MeetingEventRef: meta?.GetValueOrDefault("meetingEventRef"),
                Participants: participants,
                Language: meta?.GetValueOrDefault("language"),
                MemoryId: meta?.GetValueOrDefault("memoryId") ?? hit.EntryId));

            if (results.Count >= limit)
            {
                break;
            }
        }

        activity?.SetTag("memory.hits_count", results.Count);
        return [.. results];
    }

    /// <summary>
    /// Non-destructive inhibitory forgetting: inhibits the target entry inside <see cref="IBrainVectorStore"/>
    /// instead of physically rewriting JSONL files, keeping lineage auditable while suppressing future recall.
    /// </summary>
    public async Task DeleteByMemoryIdAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (string.IsNullOrWhiteSpace(memoryId)) { return; }
        await EnsureLegacyMigratedAsync(brainId, ct).ConfigureAwait(false);
        await _vectorStore.InhibitEntryAsync(
            new BrainId(brainId),
            memoryId.Trim(),
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ct).ConfigureAwait(false);
    }

    internal async Task<IReadOnlyList<(string Collection, VectorMemoryDocument Document)>> ReadBrainDocumentsAsync(string brainId, CancellationToken ct = default)
    {
        await EnsureLegacyMigratedAsync(brainId, ct).ConfigureAwait(false);
        var hits = await _vectorStore.SearchTopKAsync(new BrainId(brainId), null, ReadOnlyMemory<float>.Empty, null, null, 4096, ct).ConfigureAwait(false);
        return [.. hits.Select(h => (h.Collection, new VectorMemoryDocument(
            Id: h.EntryId,
            Kind: h.Kind,
            Title: h.Title,
            Text: h.Text,
            OccurredAt: h.OccurredAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(h.OccurredAtUnixMs) : null,
            RecordingFileId: h.Metadata?.GetValueOrDefault("recordingFileId"),
            MeetingEventRef: h.Metadata?.GetValueOrDefault("meetingEventRef"),
            Participants: ParseParticipantsMeta(h.Metadata?.GetValueOrDefault("participants")),
            Project: h.Metadata?.GetValueOrDefault("project"),
            Language: h.Metadata?.GetValueOrDefault("language"),
            ConversationId: h.Metadata?.GetValueOrDefault("conversationId"),
            Speaker: h.Metadata?.GetValueOrDefault("speaker"),
            Trust: h.Metadata?.GetValueOrDefault("trust"),
            MemoryId: h.Metadata?.GetValueOrDefault("memoryId") ?? h.EntryId,
            Tag: ReconstructVectorTag(h.Metadata))))];
    }

    private static VectorTag? ReconstructVectorTag(IReadOnlyDictionary<string, string>? metadata)
    {
        if (metadata is null
            || !metadata.TryGetValue("vectorTagRepresentation", out var rep)
            || string.IsNullOrWhiteSpace(rep))
        {
            return null;
        }

        var encoder = metadata.GetValueOrDefault("vectorTagEncoder") ?? DefaultVectorTag.Encoder;
        var revision = int.TryParse(metadata.GetValueOrDefault("vectorTagRevision"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rev)
            ? rev
            : DefaultVectorTag.ReaderRevision;
        var dimensions = int.TryParse(metadata.GetValueOrDefault("vectorTagDimensions"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dim)
            ? dim
            : DefaultVectorTag.Dimensions;
        return new VectorTag(encoder, revision, rep, dimensions, DefaultVectorTag.Fields);
    }

    private static VectorCompassEntry ToCompassEntry(VectorMemoryDocument doc)
    {
        var tag = doc.Tag ?? DefaultVectorTag with
        {
            Dimensions = doc.DenseVector is { Length: > 0 } dv ? dv.Length : DefaultVectorTag.Dimensions,
            Representation = doc.DenseVector is { Length: > 0 } dv2 ? $"aligned-{dv2.Length}" : DefaultVectorTag.Representation,
        };
        var meta = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["memoryId"] = string.IsNullOrWhiteSpace(doc.MemoryId) ? doc.Id : doc.MemoryId!,
            ["vectorTagEncoder"] = tag.Encoder,
            ["vectorTagRevision"] = tag.ReaderRevision.ToString(CultureInfo.InvariantCulture),
            ["vectorTagRepresentation"] = tag.Representation,
            ["vectorTagDimensions"] = tag.Dimensions.ToString(CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrWhiteSpace(doc.RecordingFileId)) { meta["recordingFileId"] = doc.RecordingFileId; }
        if (!string.IsNullOrWhiteSpace(doc.MeetingEventRef)) { meta["meetingEventRef"] = doc.MeetingEventRef; }
        if (doc.Participants is { Length: > 0 }) { meta["participants"] = JsonSerializer.Serialize(doc.Participants, AiModuleWebJsonContext.Default.StringArray); }
        if (!string.IsNullOrWhiteSpace(doc.Project)) { meta["project"] = doc.Project; }
        if (!string.IsNullOrWhiteSpace(doc.Language)) { meta["language"] = doc.Language; }
        if (!string.IsNullOrWhiteSpace(doc.ConversationId)) { meta["conversationId"] = doc.ConversationId; }
        if (!string.IsNullOrWhiteSpace(doc.Speaker)) { meta["speaker"] = doc.Speaker; }
        if (!string.IsNullOrWhiteSpace(doc.Trust)) { meta["trust"] = doc.Trust; }

        return new VectorCompassEntry(
            EntryId: doc.Id,
            Kind: doc.Kind,
            Title: doc.Title,
            Text: doc.Text,
            Vector: doc.DenseVector ?? [],
            OccurredAtUnixMs: doc.OccurredAt?.ToUnixTimeMilliseconds() ?? 0L,
            Metadata: meta);
    }

    private static string[]? ParseParticipantsMeta(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (raw.StartsWith('['))
        {
            try
            {
                return JsonSerializer.Deserialize(raw, AiModuleWebJsonContext.Default.StringArray);
            }
            catch (JsonException)
            {
            }
        }

        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private async ValueTask EnsureLegacyMigratedAsync(string brainId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_legacyRootDirectory) || !_migratedBrains.TryAdd(brainId, 1))
        {
            return;
        }

        var safeBrain = string.Concat(brainId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        var legacyJsonl = Path.Combine(_legacyRootDirectory, safeBrain, "vectors.jsonl");
        if (!File.Exists(legacyJsonl))
        {
            return;
        }

        var byCollection = new Dictionary<string, List<VectorMemoryDocument>>(StringComparer.Ordinal);
        foreach (var line in await File.ReadAllLinesAsync(legacyJsonl, Encoding.UTF8, ct).ConfigureAwait(false))
        {
            if (string.IsNullOrWhiteSpace(line)) { continue; }
            try
            {
                var rec = JsonSerializer.Deserialize(line, AiModuleWebJsonContext.Default.PersistedVectorRecord);
                if (rec is not null && string.Equals(rec.BrainId, brainId, StringComparison.Ordinal))
                {
                    if (!byCollection.TryGetValue(rec.Collection, out var list))
                    {
                        list = [];
                        byCollection[rec.Collection] = list;
                    }

                    list.Add(rec.Document);
                }
            }
            catch (JsonException ex)
            {
                LogSkippedMalformedVectorLine(_logger, ex, brainId);
            }
        }

        var brain = new BrainId(brainId);
        foreach (var (col, docs) in byCollection)
        {
            var enriched = await EmbedMissingAsync(_embedder, docs, _aligner, ct).ConfigureAwait(false);
            await _vectorStore.UpsertBatchAsync(brain, col, [.. enriched.Select(ToCompassEntry)], ct).ConfigureAwait(false);
        }

        // Rename migrated plaintext file so future boots use only AEAD SlabBrainVectorStore
        var migratedArchive = legacyJsonl + ".migrated";
        if (!File.Exists(migratedArchive))
        {
            File.Move(legacyJsonl, migratedArchive);
        }
    }

    internal static HashSet<string> TokenizeBilingual(string? text)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) { return tokens; }

        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0)
            {
                if (sb.Length >= 2) { tokens.Add(sb.ToString()); }
                sb.Clear();
            }
        }

        if (sb.Length >= 2) { tokens.Add(sb.ToString()); }
        return tokens;
    }

    internal static double ScoreLexical(HashSet<string> queryTokens, string title, string text)
    {
        if (queryTokens.Count == 0) { return 1.0; }
        var docTokens = TokenizeBilingual($"{title} {text}");
        if (docTokens.Count == 0) { return 0.0; }

        var matched = 0;
        foreach (var qt in queryTokens)
        {
            if (docTokens.Contains(qt) || docTokens.Any(dt => dt.StartsWith(qt, StringComparison.OrdinalIgnoreCase)))
            {
                matched++;
            }
        }

        return matched == 0 ? 0.0 : (double)matched / queryTokens.Count;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped malformed vector JSONL line for brain '{BrainId}'")]
    private static partial void LogSkippedMalformedVectorLine(ILogger logger, Exception error, string brainId);
}

/// <summary>
/// Qdrant-backed hybrid vector + lexical memory index that embeds via <see cref="IMemoryEmbedder"/>,
/// mirrors durable local storage in <see cref="LocalHybridVectorMemoryIndex"/> (<see cref="SlabBrainVectorStore"/>),
/// upserts/searches Qdrant when a remote endpoint is configured, and degrades gracefully to the local slab on outage.
/// </summary>
internal sealed partial class QdrantHybridVectorMemoryIndex : IVectorMemoryIndex
{
    private static readonly string[] Collections =
    [
        IVectorMemoryIndex.EpisodicSummariesCollection,
        IVectorMemoryIndex.TranscriptChunksCollection,
    ];

    private readonly LocalHybridVectorMemoryIndex _fallback;
    private readonly IMemoryEmbedder _embedder;
    private readonly IQdrant? _qdrant;
    private readonly IConfiguration? _configuration;
    private readonly ILogger _logger;
    private readonly bool? _remoteOverride;
    private readonly ConcurrentDictionary<string, byte> _ensuredCollections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string BrainId, int VectorSize), byte> _backfilledBrains = new();

    public QdrantHybridVectorMemoryIndex(
        LocalHybridVectorMemoryIndex fallback,
        IMemoryEmbedder embedder,
        IQdrant? qdrant = null,
        IConfiguration? configuration = null,
        ILogger<QdrantHybridVectorMemoryIndex>? logger = null,
        bool? isRemoteConfigured = null)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        ArgumentNullException.ThrowIfNull(embedder);
        _fallback = fallback;
        _embedder = embedder;
        _qdrant = qdrant;
        _configuration = configuration;
        _logger = (ILogger?)logger ?? NullLogger<QdrantHybridVectorMemoryIndex>.Instance;
        _remoteOverride = isRemoteConfigured;
    }

    internal bool IsRemoteConfigured
        => _qdrant is not null && (_remoteOverride ?? HasConfiguredEndpoint(_configuration));

    internal static Guid DeterministicPointId(string brainId, string collection, string documentId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{brainId}:{collection}:{documentId}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    internal static string ResolveRemoteCollectionName(string logicalCollection, int vectorSize)
        => vectorSize > 0 && vectorSize != HybridMemoryEmbedder.LocalDimension
            ? $"{logicalCollection}_v2_{vectorSize}"
            : logicalCollection;

    public async Task UpsertAsync(string brainId, string collection, VectorMemoryDocument document, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(document);

        using var activity = MemoryTelemetry.Source.StartActivity("memory.qdrant.upsert");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("qdrant.collection", collection);

        // Always keep local Sovereign SlabBrainVectorStore warm for Graph B Resonance & offline sovereignty
        await _fallback.UpsertAsync(brainId, collection, document, ct).ConfigureAwait(false);
        if (!IsRemoteConfigured || _qdrant is null)
        {
            return;
        }

        var vector = document.DenseVector is { Length: > 0 } existing
            ? existing
            : await _embedder.EmbedAsync($"{document.Title} {document.Text}".Trim(), ct).ConfigureAwait(false);
        var enriched = ReferenceEquals(vector, document.DenseVector)
            ? document
            : document with { DenseVector = vector };

        try
        {
            var remoteCollection = ResolveRemoteCollectionName(collection, vector.Length);
            await EnsureCollectionOnceAsync(remoteCollection, vector.Length, ct).ConfigureAwait(false);
            var pointId = DeterministicPointId(brainId, collection, enriched.Id);
            var payload = BuildPayload(brainId, collection, enriched);
            await _qdrant.UpsertAsync(remoteCollection, [new QdrantPoint(pointId, vector, payload)], ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Qdrant upsert failed for brain '{BrainId}' collection '{Collection}'; local slab already updated.", brainId, collection);
        }
    }

    public async Task UpsertBatchAsync(BrainId brain, string collection, IReadOnlyList<VectorMemoryDocument> documents, CancellationToken ct = default)
    {
        var brainId = brain.Value;
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Count == 0) { return; }

        using var activity = MemoryTelemetry.Source.StartActivity("memory.qdrant.upsert_batch");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("qdrant.collection", collection);
        activity?.SetTag("qdrant.points_count", documents.Count);

        await _fallback.UpsertBatchAsync(brain, collection, documents, ct).ConfigureAwait(false);
        if (!IsRemoteConfigured || _qdrant is null)
        {
            return;
        }

        var enriched = await LocalHybridVectorMemoryIndex.EmbedMissingAsync(_embedder, documents, aligner: null, ct).ConfigureAwait(false);
        try
        {
            foreach (var group in enriched.GroupBy(static d => d.DenseVector!.Length))
            {
                var remoteCollection = ResolveRemoteCollectionName(collection, group.Key);
                await EnsureCollectionOnceAsync(remoteCollection, group.Key, ct).ConfigureAwait(false);
                foreach (var chunk in group.Chunk(128))
                {
                    var points = chunk
                        .Select(d => new QdrantPoint(DeterministicPointId(brainId, collection, d.Id), d.DenseVector!, BuildPayload(brainId, collection, d)))
                        .ToArray();
                    await _qdrant.UpsertAsync(remoteCollection, points, ct).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Qdrant batch upsert failed for brain '{BrainId}' collection '{Collection}'; local slab already updated.", brainId, collection);
        }
    }

    public async Task<PersonalMemoryHit[]> SearchAsync(string brainId, PersonalMemorySearchRequest request, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(request);

        using var activity = MemoryTelemetry.Source.StartActivity("memory.qdrant.search");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("memory.remote_configured", IsRemoteConfigured);

        var queryTokens = LocalHybridVectorMemoryIndex.TokenizeBilingual(request.Query);
        if (!IsRemoteConfigured || _qdrant is null)
        {
            return await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false);
        }

        try
        {
            DateTimeOffset? from = DateTimeOffset.TryParse(request.FromIso, out var f) ? f : null;
            DateTimeOffset? to = DateTimeOffset.TryParse(request.ToIso, out var t) ? t : null;
            var limit = Math.Clamp(request.Limit, 1, 50);
            var filter = new QdrantFilter(BrainId: brainId, From: from, To: to);

            if (queryTokens.Count == 0 && string.IsNullOrWhiteSpace(request.Query))
            {
                var scrolled = new List<PersonalMemoryHit>();
                foreach (var collection in Collections)
                {
                    foreach (var dim in new[] { 1536, 768, HybridMemoryEmbedder.LocalDimension })
                    {
                        var remoteName = ResolveRemoteCollectionName(collection, dim);
                        var pts = await _qdrant.ScrollAsync(remoteName, Math.Clamp(limit * 4, 16, 128), ct, filter).ConfigureAwait(false);
                        foreach (var pt in pts)
                        {
                            if (TryProjectPayloadHit(collection, pt.Id, pt.Payload, score: 1.0, request, _logger) is { } hit)
                            {
                                scrolled.Add(hit);
                            }
                        }
                    }
                }

                if (scrolled.Count == 0)
                {
                    return await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false);
                }

                return scrolled
                    .GroupBy(static h => (h.Collection, h.Id))
                    .Select(static g => g.First())
                    .OrderByDescending(static h => h.OccurredAt ?? DateTimeOffset.MinValue)
                    .Take(limit)
                    .ToArray();
            }

            var perCollectionLimit = Math.Clamp(limit * 3, 12, 100);
            var queryVector = await _embedder.EmbedAsync(request.Query, ct).ConfigureAwait(false);

            var candidates = new List<(PersonalMemoryHit Hit, double Dense, double Lexical)>();
            foreach (var collection in Collections)
            {
                var remoteCollection = ResolveRemoteCollectionName(collection, queryVector.Length);
                if (queryVector.Length > 0)
                {
                    await EnsureCollectionOnceAsync(remoteCollection, queryVector.Length, ct).ConfigureAwait(false);
                }

                var hits = await _qdrant.SearchAsync(remoteCollection, queryVector, filter, perCollectionLimit, ct).ConfigureAwait(false);
                foreach (var hit in hits)
                {
                    var title = GetPayload(hit.Payload, "title") ?? string.Empty;
                    var text = GetPayload(hit.Payload, "text") ?? string.Empty;
                    var lexical = LocalHybridVectorMemoryIndex.ScoreLexical(queryTokens, title, text);
                    var dense = Math.Clamp(hit.Score, 0.0, 1.0);
                    if (TryProjectPayloadHit(collection, hit.Id, hit.Payload, dense, request, _logger) is { } projected)
                    {
                        candidates.Add((projected, dense, lexical));
                    }
                }
            }

            var fused = LocalHybridVectorMemoryIndex.FuseByReciprocalRank(candidates);
            if (fused.Count == 0)
            {
                if (queryVector.Length > 0 && queryVector.Length != HybridMemoryEmbedder.LocalDimension)
                {
                    _ = TryScheduleSemanticBackfillAsync(brainId, queryVector.Length);
                }

                return await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false);
            }

            activity?.SetTag("memory.hits_count", Math.Min(fused.Count, limit));
            return fused
                .Select(static f => f.Item with { Score = f.Score })
                .OrderByDescending(static h => h.Score)
                .ThenByDescending(static h => h.OccurredAt ?? DateTimeOffset.MinValue)
                .Take(limit)
                .ToArray();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Qdrant search failed for brain '{BrainId}'; falling back to local slab vector index.", brainId);
            return await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false);
        }
    }

    public async Task DeleteByMemoryIdAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (string.IsNullOrWhiteSpace(memoryId)) { return; }
        var cleanId = memoryId.Trim();
        await _fallback.DeleteByMemoryIdAsync(brainId, cleanId, ct).ConfigureAwait(false);
        if (!IsRemoteConfigured || _qdrant is null) { return; }

        try
        {
            var filter = new QdrantFilter(BrainId: brainId, MemoryId: cleanId);
            foreach (var collection in Collections)
            {
                foreach (var dim in new[] { 1536, 768, HybridMemoryEmbedder.LocalDimension })
                {
                    await _qdrant.DeleteAsync(ResolveRemoteCollectionName(collection, dim), filter, ct).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Qdrant delete failed for brain '{BrainId}' memory '{MemoryId}'.", brainId, cleanId);
        }
    }

    private static PersonalMemoryHit? TryProjectPayloadHit(
        string logicalCollection,
        Guid pointId,
        IReadOnlyDictionary<string, string> payload,
        double score,
        PersonalMemorySearchRequest request,
        ILogger logger)
    {
        var kind = GetPayload(payload, "kind") ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(request.Kind)
            && !string.Equals(kind, request.Kind, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var project = GetPayload(payload, "project");
        if (!string.IsNullOrWhiteSpace(request.Project)
            && !string.Equals(project, request.Project, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var participants = ParseParticipants(GetPayload(payload, "participants"), logger);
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
            Id: GetPayload(payload, "docId") ?? pointId.ToString("D"),
            Collection: logicalCollection,
            Kind: kind,
            Title: title,
            Snippet: snippet,
            Score: score,
            OccurredAt: occurredAt,
            RecordingFileId: GetPayload(payload, "recordingFileId"),
            MeetingEventRef: GetPayload(payload, "meetingEventRef"),
            Participants: participants,
            Language: GetPayload(payload, "language"),
            MemoryId: GetPayload(payload, "memoryId") ?? GetPayload(payload, "docId") ?? pointId.ToString("D"));
    }

    private async Task TryScheduleSemanticBackfillAsync(string brainId, int targetVectorSize)
    {
        if (_qdrant is null || !_backfilledBrains.TryAdd((brainId, targetVectorSize), 0))
        {
            return;
        }

        try
        {
            var docs = await _fallback.ReadBrainDocumentsAsync(brainId, CancellationToken.None).ConfigureAwait(false);
            foreach (var (logicalCollection, doc) in docs)
            {
                if (doc.DenseVector?.Length == targetVectorSize)
                {
                    continue;
                }

                var reembedded = await _embedder.EmbedAsync($"{doc.Title} {doc.Text}".Trim(), CancellationToken.None).ConfigureAwait(false);
                if (reembedded.Length != targetVectorSize)
                {
                    return;
                }

                var remoteCollection = ResolveRemoteCollectionName(logicalCollection, reembedded.Length);
                await EnsureCollectionOnceAsync(remoteCollection, reembedded.Length, CancellationToken.None).ConfigureAwait(false);
                var pointId = DeterministicPointId(brainId, logicalCollection, doc.Id);
                var payload = BuildPayload(brainId, logicalCollection, doc);
                await _qdrant.UpsertAsync(remoteCollection, [new QdrantPoint(pointId, reembedded, payload)], CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Background semantic vector backfill skipped for brain '{BrainId}'.", brainId);
        }
    }

    private async Task EnsureCollectionOnceAsync(string collection, int vectorSize, CancellationToken ct)
    {
        if (_qdrant is null || _ensuredCollections.ContainsKey(collection))
        {
            return;
        }

        await _qdrant.EnsureCollectionAsync(collection, vectorSize, ct).ConfigureAwait(false);
        _ensuredCollections.TryAdd(collection, 0);
    }

    private static Dictionary<string, string> BuildPayload(string brainId, string collection, VectorMemoryDocument doc)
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
        if (!string.IsNullOrWhiteSpace(doc.RecordingFileId)) { payload["recordingFileId"] = doc.RecordingFileId; }
        if (!string.IsNullOrWhiteSpace(doc.MeetingEventRef)) { payload["meetingEventRef"] = doc.MeetingEventRef; }
        if (doc.Participants is { Length: > 0 }) { payload["participants"] = JsonSerializer.Serialize(doc.Participants, AiModuleWebJsonContext.Default.StringArray); }
        if (!string.IsNullOrWhiteSpace(doc.Project)) { payload["project"] = doc.Project; }
        if (!string.IsNullOrWhiteSpace(doc.Language)) { payload["language"] = doc.Language; }
        if (!string.IsNullOrWhiteSpace(doc.ConversationId)) { payload["conversationId"] = doc.ConversationId; }
        if (!string.IsNullOrWhiteSpace(doc.Speaker)) { payload["speaker"] = doc.Speaker; }
        if (!string.IsNullOrWhiteSpace(doc.Trust)) { payload["trust"] = doc.Trust; }
        return payload;
    }

    private static string? GetPayload(IReadOnlyDictionary<string, string> payload, string key)
        => payload.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static string[]? ParseParticipants(string? raw, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return null; }
        if (raw.StartsWith('['))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize(raw, AiModuleWebJsonContext.Default.StringArray);
                if (parsed is { Length: > 0 }) { return parsed; }
            }
            catch (JsonException ex)
            {
                LogParticipantsFallback(logger, ex);
            }
        }

        var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length > 0 ? parts : null;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Falling back to comma-split participants payload")]
    private static partial void LogParticipantsFallback(ILogger logger, Exception error);

    private static bool HasConfiguredEndpoint(IConfiguration? configuration)
    {
        var raw = configuration?.GetConnectionString("qdrant")
            ?? configuration?["Qdrant:Endpoint"]
            ?? Environment.GetEnvironmentVariable("QDRANT_URL");
        if (string.IsNullOrWhiteSpace(raw)) { return false; }
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("Endpoint=", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(part["Endpoint=".Length..]))
            {
                return true;
            }
        }
        return raw.StartsWith("http", StringComparison.OrdinalIgnoreCase);
    }
}
