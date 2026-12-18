using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Packages;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Tracks indexed knowledge chunks and VFS paths by <c>package:{id}@{version}</c> provenance
/// so uninstalling a Knowledge Bundle cleanly purges bundle artifacts without touching user-authored memories.
/// </summary>
public sealed class KnowledgeBundleProvenanceIndex
{
    private readonly ConcurrentDictionary<string, IndexedKnowledgeItem> _items = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, HashSet<string>> _vfsByProvenance = new(StringComparer.Ordinal);

    public void AddItem(string itemId, string content, string? provenanceTag, bool isUserAuthored = false)
    {
        _items[itemId] = new IndexedKnowledgeItem(itemId, content, provenanceTag, isUserAuthored);
    }

    public void TrackVfsPath(string provenanceTag, string vfsPath)
    {
        var set = _vfsByProvenance.GetOrAdd(provenanceTag, static _ => new HashSet<string>(StringComparer.Ordinal));
        lock (set)
        {
            set.Add(vfsPath);
        }
    }

    public IReadOnlyList<IndexedKnowledgeItem> ListAll() => [.. _items.Values];

    public IReadOnlyList<string> ListVfsPaths(string provenanceTag)
    {
        if (!_vfsByProvenance.TryGetValue(provenanceTag, out var set))
        {
            return [];
        }

        lock (set)
        {
            return [.. set];
        }
    }

    public (int RemovedChunks, int RemovedVfsPaths) PurgeByProvenance(string provenanceTag)
    {
        var removedChunks = 0;
        foreach (var kv in _items)
        {
            if (!kv.Value.IsUserAuthored
                && string.Equals(kv.Value.ProvenanceTag, provenanceTag, StringComparison.Ordinal))
            {
                if (_items.TryRemove(kv.Key, out _))
                {
                    removedChunks++;
                }
            }
        }

        var removedVfs = 0;
        if (_vfsByProvenance.TryRemove(provenanceTag, out var paths))
        {
            lock (paths)
            {
                removedVfs = paths.Count;
            }
        }

        return (removedChunks, removedVfs);
    }
}

public sealed record IndexedKnowledgeItem(
    string ItemId,
    string Content,
    string? ProvenanceTag,
    bool IsUserAuthored);

/// <summary>
/// Domain service for packing, verifying, installing, and uninstalling <c>.intochatkb</c> Knowledge Bundles.
/// Enforces <see cref="IOsKnowledgeIngestor.IsBlockedByVaultOrPiiGate"/> at both pack time and install/ingest time.
/// </summary>
public sealed class KnowledgeBundleService(
    IOsKnowledgeIngestor? ingestor = null,
    KnowledgeBundleProvenanceIndex? provenanceIndex = null)
{
    public const string ManifestEntryName = "manifest.json";
    public const string CorpusEntryName = "corpus.jsonl";

    private readonly IOsKnowledgeIngestor _ingestor = ingestor ?? new OsKnowledgeIngestor();
    private readonly KnowledgeBundleProvenanceIndex _index = provenanceIndex ?? new KnowledgeBundleProvenanceIndex();

    public KnowledgeBundleProvenanceIndex ProvenanceIndex => _index;

    public (bool Succeeded, byte[]? ArchiveBytes, KnowledgeBundleManifest? Manifest, string? Error) Pack(
        string packageId,
        string version,
        string domainPrefix,
        IReadOnlyList<KnowledgeBundleChunk> chunks,
        string? embeddingModelId = null,
        DateTimeOffset? createdAtUtc = null)
    {
        if (string.IsNullOrWhiteSpace(packageId) || string.IsNullOrWhiteSpace(version))
        {
            return (false, null, null, "PackageId and Version are required.");
        }

        if (chunks is null || chunks.Count == 0)
        {
            return (false, null, null, "At least one knowledge chunk is required.");
        }

        var provenanceTag = $"package:{packageId}@{version}";
        var corpusBuilder = new StringBuilder();
        for (var i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            var envelope = new KnowledgeEnvelope(
                BrainId: "package-pack",
                SourceId: $"{provenanceTag}/{chunk.Id}",
                SourceKind: "knowledge-bundle",
                Collection: domainPrefix,
                Title: chunk.Title,
                Text: chunk.Content,
                OccurredAt: createdAtUtc ?? DateTimeOffset.UtcNow,
                Tags: chunk.Tags);

            if (_ingestor.IsBlockedByVaultOrPiiGate(envelope, out var reason))
            {
                return (false, null, null, $"Chunk '{chunk.Id}' blocked at pack time by Vault/PII gate: {reason}");
            }

            var computedSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(chunk.Content))).ToLowerInvariant();
            var normalized = chunk with { ContentSha256 = computedSha };
            corpusBuilder.AppendLine(JsonSerializer.Serialize(normalized, PackageJsonContext.Default.KnowledgeBundleChunk));
        }

        var corpusBytes = Encoding.UTF8.GetBytes(corpusBuilder.ToString());
        var corpusSha256 = Convert.ToHexString(SHA256.HashData(corpusBytes)).ToLowerInvariant();
        var manifest = new KnowledgeBundleManifest(
            PackageId: packageId,
            Version: version,
            DomainPrefix: domainPrefix,
            EmbeddingModelId: embeddingModelId,
            ChunkCount: chunks.Count,
            ContentSha256: corpusSha256,
            CreatedAtUtc: createdAtUtc ?? DateTimeOffset.UtcNow);

        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var manifestEntry = archive.CreateEntry(ManifestEntryName, CompressionLevel.Optimal);
            using (var writer = manifestEntry.Open())
            {
                var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, PackageJsonContext.Default.KnowledgeBundleManifest);
                writer.Write(manifestBytes);
            }

            var corpusEntry = archive.CreateEntry(CorpusEntryName, CompressionLevel.Optimal);
            using (var writer = corpusEntry.Open())
            {
                writer.Write(corpusBytes);
            }
        }

        return (true, ms.ToArray(), manifest, null);
    }

    public KnowledgeBundleInstallResult Install(byte[] archiveBytes, string brainId)
    {
        if (archiveBytes is null || archiveBytes.Length == 0)
        {
            return new KnowledgeBundleInstallResult(false, "", 0, [], "Knowledge bundle archive is empty.");
        }

        var virtualRoot = Path.Combine(Path.GetTempPath(), "intochat-kb-verify");
        using var ms = new MemoryStream(archiveBytes, writable: false);
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        }
        catch (InvalidDataException)
        {
            return new KnowledgeBundleInstallResult(false, "", 0, [], "Knowledge bundle is not a valid ZIP archive.");
        }

        using (archive)
        {
            if (!PackageArchiveValidator.ValidateZipContainment(archive, virtualRoot, out var zipError))
            {
                return new KnowledgeBundleInstallResult(false, "", 0, [], zipError);
            }

            var manifestEntry = archive.GetEntry(ManifestEntryName);
            var corpusEntry = archive.GetEntry(CorpusEntryName);
            if (manifestEntry is null || corpusEntry is null)
            {
                return new KnowledgeBundleInstallResult(false, "", 0, [], "Knowledge bundle must contain manifest.json and corpus.jsonl.");
            }

            KnowledgeBundleManifest? manifest;
            using (var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8))
            {
                manifest = JsonSerializer.Deserialize(reader.ReadToEnd(), PackageJsonContext.Default.KnowledgeBundleManifest);
            }

            if (manifest is null || string.IsNullOrWhiteSpace(manifest.PackageId) || string.IsNullOrWhiteSpace(manifest.Version))
            {
                return new KnowledgeBundleInstallResult(false, "", 0, [], "Knowledge bundle manifest is invalid.");
            }

            byte[] corpusBytes;
            using (var corpusStream = corpusEntry.Open())
            using (var buffer = new MemoryStream())
            {
                corpusStream.CopyTo(buffer);
                corpusBytes = buffer.ToArray();
            }

            var actualSha = Convert.ToHexString(SHA256.HashData(corpusBytes)).ToLowerInvariant();
            if (!string.Equals(actualSha, manifest.ContentSha256, StringComparison.OrdinalIgnoreCase))
            {
                return new KnowledgeBundleInstallResult(false, manifest.ProvenanceTag, 0, [], "Knowledge bundle corpus SHA-256 digest mismatch.");
            }

            var provenanceTag = manifest.ProvenanceTag;
            var chunks = new List<KnowledgeBundleChunk>();
            using (var lineReader = new StringReader(Encoding.UTF8.GetString(corpusBytes)))
            {
                while (lineReader.ReadLine() is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    var chunk = JsonSerializer.Deserialize(line, PackageJsonContext.Default.KnowledgeBundleChunk);
                    if (chunk is null)
                    {
                        continue;
                    }

                    var envelope = new KnowledgeEnvelope(
                        BrainId: brainId,
                        SourceId: $"{provenanceTag}/{chunk.Id}",
                        SourceKind: "knowledge-bundle",
                        Collection: manifest.DomainPrefix,
                        Title: chunk.Title,
                        Text: chunk.Content,
                        OccurredAt: manifest.CreatedAtUtc,
                        Tags: [provenanceTag, .. chunk.Tags ?? []]);

                    if (_ingestor.IsBlockedByVaultOrPiiGate(envelope, out var piiReason))
                    {
                        return new KnowledgeBundleInstallResult(false, provenanceTag, 0, [], $"Chunk '{chunk.Id}' blocked at install time by Vault/PII gate: {piiReason}");
                    }

                    chunks.Add(chunk);
                }
            }

            var vfsPaths = new List<string>(chunks.Count + 1);
            var bundleVfsPath = $"vfs-v1/{brainId}/packages/{manifest.PackageId}/{manifest.Version}/corpus.intochatkb";
            _index.TrackVfsPath(provenanceTag, bundleVfsPath);
            vfsPaths.Add(bundleVfsPath);

            foreach (var chunk in chunks)
            {
                var itemId = $"{provenanceTag}:{chunk.Id}";
                _index.AddItem(itemId, chunk.Content, provenanceTag, isUserAuthored: false);
                var chunkVfsPath = $"vfs-v1/{brainId}/packages/{manifest.PackageId}/{manifest.Version}/chunks/{chunk.Id}.json";
                _index.TrackVfsPath(provenanceTag, chunkVfsPath);
                vfsPaths.Add(chunkVfsPath);
            }

            return new KnowledgeBundleInstallResult(true, provenanceTag, chunks.Count, [.. vfsPaths]);
        }
    }

    public KnowledgeBundleUninstallResult Uninstall(string packageId, string version)
    {
        var provenanceTag = $"package:{packageId}@{version}";
        var (removedChunks, removedVfs) = _index.PurgeByProvenance(provenanceTag);
        return new KnowledgeBundleUninstallResult(true, provenanceTag, removedChunks, removedVfs);
    }
}
