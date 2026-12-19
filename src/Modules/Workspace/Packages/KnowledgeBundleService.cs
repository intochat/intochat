using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Packages;

namespace IntoChat.OS.Modules.Apps;

public sealed class KnowledgeBundleProvenanceIndex
{
    private readonly ConcurrentDictionary<string, IndexedKnowledgeItem> _items = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, HashSet<string>> _vfsByProvenance = new(StringComparer.Ordinal);

    public void AddItem(string itemId, string content, string? provenanceTag, bool isUserAuthored = false)
        => _items[itemId] = new(itemId, content, provenanceTag, isUserAuthored);

    public void TrackVfsPath(string provenanceTag, string vfsPath)
    {
        var set = _vfsByProvenance.GetOrAdd(provenanceTag, static _ => new HashSet<string>(StringComparer.Ordinal));
        lock (set) { set.Add(vfsPath); }
    }

    public IReadOnlyList<IndexedKnowledgeItem> ListAll() => [.. _items.Values];

    public IReadOnlyList<string> ListVfsPaths(string provenanceTag)
    {
        if (!_vfsByProvenance.TryGetValue(provenanceTag, out var set)) { return []; }
        lock (set) { return [.. set]; }
    }

    public (int RemovedChunks, int RemovedVfsPaths) PurgeByProvenance(string provenanceTag)
    {
        var removedChunks = 0;
        foreach (var kv in _items)
        {
            if (!kv.Value.IsUserAuthored && string.Equals(kv.Value.ProvenanceTag, provenanceTag, StringComparison.Ordinal) && _items.TryRemove(kv.Key, out _))
            { removedChunks++; }
        }
        var removedVfs = 0;
        if (_vfsByProvenance.TryRemove(provenanceTag, out var paths)) { lock (paths) { removedVfs = paths.Count; } }
        return (removedChunks, removedVfs);
    }
}

public sealed record IndexedKnowledgeItem(string ItemId, string Content, string? ProvenanceTag, bool IsUserAuthored);

public sealed class KnowledgeBundleService(IOsKnowledgeIngestor? ingestor = null, KnowledgeBundleProvenanceIndex? provenanceIndex = null)
{
    public const string ManifestEntryName = "manifest.json";
    public const string CorpusEntryName = "corpus.jsonl";

    private readonly IOsKnowledgeIngestor? _ingestor = ingestor;
    private readonly KnowledgeBundleProvenanceIndex _index = provenanceIndex ?? new KnowledgeBundleProvenanceIndex();

    public KnowledgeBundleProvenanceIndex ProvenanceIndex => _index;

    public (bool Succeeded, byte[]? ArchiveBytes, KnowledgeBundleManifest? Manifest, string? Error) Pack(
        string packageId, string version, string domainPrefix, IReadOnlyList<KnowledgeBundleChunk> chunks,
        string? embeddingModelId = null, DateTimeOffset? createdAtUtc = null)
    {
        if (string.IsNullOrWhiteSpace(packageId) || string.IsNullOrWhiteSpace(version)) { return (false, null, null, "PackageId and Version are required."); }
        if (chunks is null || chunks.Count == 0) { return (false, null, null, "At least one knowledge chunk is required."); }
        var corpusText = BuildCorpusJsonl(packageId, version, domainPrefix, chunks, createdAtUtc, out var gateError);
        if (gateError is not null) { return (false, null, null, gateError); }
        var corpusBytes = Encoding.UTF8.GetBytes(corpusText!);
        var manifest = new KnowledgeBundleManifest(packageId, version, domainPrefix, embeddingModelId, chunks.Count, CanonicalSha256.Hex(corpusBytes), createdAtUtc ?? DateTimeOffset.UtcNow);
        return (true, WriteBundleZip(manifest, corpusBytes), manifest, null);
    }

    public KnowledgeBundleInstallResult Install(byte[] archiveBytes, string brainId)
    {
        if (archiveBytes is null || archiveBytes.Length == 0) { return new(false, "", 0, [], "Knowledge bundle archive is empty."); }
        using var ms = new MemoryStream(archiveBytes, writable: false);
        ZipArchive archive;
        try { archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false); }
        catch (InvalidDataException) { return new(false, "", 0, [], "Knowledge bundle is not a valid ZIP archive."); }
        using (archive) { return InstallFromArchive(archive, brainId); }
    }

    public KnowledgeBundleUninstallResult Uninstall(string packageId, string version)
    {
        var tag = $"package:{packageId}@{version}";
        var (removedChunks, removedVfs) = _index.PurgeByProvenance(tag);
        return new(true, tag, removedChunks, removedVfs);
    }

    private string? BuildCorpusJsonl(
        string packageId, string version, string domainPrefix, IReadOnlyList<KnowledgeBundleChunk> chunks, DateTimeOffset? createdAtUtc, out string? error)
    {
        var provenanceTag = $"package:{packageId}@{version}";
        var sb = new StringBuilder();
        foreach (var chunk in chunks)
        {
            var env = new KnowledgeEnvelope("package-pack", $"{provenanceTag}/{chunk.Id}", "knowledge-bundle", domainPrefix, chunk.Title, chunk.Content, createdAtUtc ?? DateTimeOffset.UtcNow, Tags: chunk.Tags);
            var blocked = _ingestor is not null ? _ingestor.IsBlockedByVaultOrPiiGate(env, out var reason) : PackageArchiveValidator.IsBlockedByVaultOrPiiGate(env, out reason);
            if (blocked) { error = $"Chunk '{chunk.Id}' blocked at pack time by Vault/PII gate: {reason}"; return null; }
            sb.AppendLine(JsonSerializer.Serialize(chunk with { ContentSha256 = CanonicalSha256.Hex(chunk.Content) }, PackageJsonContext.Default.KnowledgeBundleChunk));
        }
        error = null;
        return sb.ToString();
    }

    private static byte[] WriteBundleZip(KnowledgeBundleManifest manifest, byte[] corpusBytes)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var mw = archive.CreateEntry(ManifestEntryName, CompressionLevel.Optimal).Open())
            { mw.Write(JsonSerializer.SerializeToUtf8Bytes(manifest, PackageJsonContext.Default.KnowledgeBundleManifest)); }
            using var cw = archive.CreateEntry(CorpusEntryName, CompressionLevel.Optimal).Open();
            cw.Write(corpusBytes);
        }
        return ms.ToArray();
    }

    private KnowledgeBundleInstallResult InstallFromArchive(ZipArchive archive, string brainId)
    {
        if (!PackageArchiveValidator.ValidateZipContainment(archive, Path.Combine(Path.GetTempPath(), "intochat-kb-verify"), out var zipErr))
        { return new(false, "", 0, [], zipErr); }
        var manifestEntry = archive.GetEntry(ManifestEntryName);
        var corpusEntry = archive.GetEntry(CorpusEntryName);
        if (manifestEntry is null || corpusEntry is null) { return new(false, "", 0, [], "Knowledge bundle must contain manifest.json and corpus.jsonl."); }
        KnowledgeBundleManifest? manifest;
        using (var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8))
        { manifest = JsonSerializer.Deserialize(reader.ReadToEnd(), PackageJsonContext.Default.KnowledgeBundleManifest); }
        if (manifest is null || string.IsNullOrWhiteSpace(manifest.PackageId) || string.IsNullOrWhiteSpace(manifest.Version))
        { return new(false, "", 0, [], "Knowledge bundle manifest is invalid."); }
        var corpusBytes = ReadEntryBytes(corpusEntry);
        if (!CanonicalSha256.Matches(corpusBytes, manifest.ContentSha256))
        { return new(false, manifest.ProvenanceTag, 0, [], "Knowledge bundle corpus SHA-256 digest mismatch."); }
        return ParseAndIndexChunks(manifest, corpusBytes, brainId);
    }

    private KnowledgeBundleInstallResult ParseAndIndexChunks(KnowledgeBundleManifest manifest, byte[] corpusBytes, string brainId)
    {
        var tag = manifest.ProvenanceTag;
        var chunks = new List<KnowledgeBundleChunk>();
        using var lineReader = new StringReader(Encoding.UTF8.GetString(corpusBytes));
        while (lineReader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) { continue; }
            var chunk = JsonSerializer.Deserialize(line, PackageJsonContext.Default.KnowledgeBundleChunk);
            if (chunk is null) { continue; }
            var env = new KnowledgeEnvelope(brainId, $"{tag}/{chunk.Id}", "knowledge-bundle", manifest.DomainPrefix, chunk.Title, chunk.Content, manifest.CreatedAtUtc, Tags: [tag, .. chunk.Tags ?? []]);
            var blocked = _ingestor is not null ? _ingestor.IsBlockedByVaultOrPiiGate(env, out var reason) : PackageArchiveValidator.IsBlockedByVaultOrPiiGate(env, out reason);
            if (blocked)
            { return new(false, tag, 0, [], $"Chunk '{chunk.Id}' blocked at install time by Vault/PII gate: {reason}"); }
            chunks.Add(chunk);
        }
        return TrackInstalledVfs(manifest, tag, brainId, chunks);
    }

    private KnowledgeBundleInstallResult TrackInstalledVfs(KnowledgeBundleManifest manifest, string tag, string brainId, List<KnowledgeBundleChunk> chunks)
    {
        var vfsPaths = new List<string>(chunks.Count + 1) { $"vfs-v1/{brainId}/packages/{manifest.PackageId}/{manifest.Version}/corpus.intochatkb" };
        _index.TrackVfsPath(tag, vfsPaths[0]);
        foreach (var chunk in chunks)
        {
            _index.AddItem($"{tag}:{chunk.Id}", chunk.Content, tag, isUserAuthored: false);
            var chunkPath = $"vfs-v1/{brainId}/packages/{manifest.PackageId}/{manifest.Version}/chunks/{chunk.Id}.json";
            _index.TrackVfsPath(tag, chunkPath);
            vfsPaths.Add(chunkPath);
        }
        return new(true, tag, chunks.Count, [.. vfsPaths]);
    }

    private static byte[] ReadEntryBytes(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
