using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Supervisor;

public sealed record SoftwareLockEntry(
    string FullName,
    string ActiveRevision,
    string ExecutableOrArtifactPath,
    string MerkleRootCid,
    string? PreviousRevision = null,
    DateTimeOffset UpdatedAt = default);

public sealed record SoftwareLockDocument(
    int SchemaVersion,
    DateTimeOffset UpdatedAt,
    IReadOnlyDictionary<string, SoftwareLockEntry> Entries)
{
    public static SoftwareLockDocument Empty(DateTimeOffset now)
        => new(1, now, new Dictionary<string, SoftwareLockEntry>(StringComparer.OrdinalIgnoreCase));
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SoftwareLockEntry))]
[JsonSerializable(typeof(SoftwareLockDocument))]
internal sealed partial class SoftwareLockJsonContext : JsonSerializerContext;

public sealed class AtomicSoftwareLockStore(string stateDirectory, TimeProvider? clock = null)
{
    public const string LockFileName = "software.lock.json";
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();

    public string LockFilePath => Path.Combine(stateDirectory, LockFileName);

    public SoftwareLockDocument Read()
    {
        lock (_gate)
        {
            if (!File.Exists(LockFilePath))
            {
                return SoftwareLockDocument.Empty(_clock.GetUtcNow());
            }

            var bytes = File.ReadAllBytes(LockFilePath);
            return JsonSerializer.Deserialize(bytes, SoftwareLockJsonContext.Default.SoftwareLockDocument)
                ?? SoftwareLockDocument.Empty(_clock.GetUtcNow());
        }
    }

    public SoftwareLockEntry? Find(SoftwareId id)
        => Read().Entries.TryGetValue(id.FullName, out var entry) ? entry : null;

    public SoftwareLockEntry FlipRevision(
        SoftwareId id,
        string nextRevision,
        string artifactPath,
        string merkleRootCid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nextRevision);
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(merkleRootCid);

        lock (_gate)
        {
            var current = Read();
            var now = _clock.GetUtcNow();
            var nextMap = new Dictionary<string, SoftwareLockEntry>(current.Entries, StringComparer.OrdinalIgnoreCase);
            var previousRevision = nextMap.TryGetValue(id.FullName, out var prior) ? prior.ActiveRevision : null;

            var entry = new SoftwareLockEntry(
                id.FullName,
                NormalizeRevision(nextRevision),
                Path.GetFullPath(artifactPath),
                merkleRootCid,
                previousRevision,
                now);
            nextMap[id.FullName] = entry;

            WriteAtomically(new SoftwareLockDocument(1, now, nextMap));
            return entry;
        }
    }

    public SoftwareLockEntry? Rollback(SoftwareId id, string previousArtifactPath, string previousMerkleCid)
    {
        lock (_gate)
        {
            var current = Read();
            if (!current.Entries.TryGetValue(id.FullName, out var active) || string.IsNullOrWhiteSpace(active.PreviousRevision))
            {
                return null;
            }

            var now = _clock.GetUtcNow();
            var nextMap = new Dictionary<string, SoftwareLockEntry>(current.Entries, StringComparer.OrdinalIgnoreCase);
            var restored = new SoftwareLockEntry(
                id.FullName,
                active.PreviousRevision,
                Path.GetFullPath(previousArtifactPath),
                previousMerkleCid,
                PreviousRevision: null,
                UpdatedAt: now);
            nextMap[id.FullName] = restored;

            WriteAtomically(new SoftwareLockDocument(1, now, nextMap));
            return restored;
        }
    }

    public static string NormalizeRevision(string revision)
    {
        var trimmed = revision.Trim();
        return trimmed.StartsWith("rev-", StringComparison.OrdinalIgnoreCase)
            ? "rev-" + trimmed[4..]
            : "rev-" + trimmed;
    }

    private void WriteAtomically(SoftwareLockDocument document)
    {
        Directory.CreateDirectory(stateDirectory);
        var tempPath = Path.Combine(stateDirectory, $".tmp-{Guid.NewGuid():N}.lock");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, SoftwareLockJsonContext.Default.SoftwareLockDocument);
        using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }

        File.Move(tempPath, LockFilePath, overwrite: true);
    }
}
