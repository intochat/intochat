using System.Text.Json;
using IntoChat.Software;

namespace IntoChat.Host.Provisioning;

public sealed class StageZeroSoftwareLock
{
    private readonly Lock _gate = new();
    private readonly string _lockPath;

    public StageZeroSoftwareLock(string? lockPath = null)
    {
        _lockPath = string.IsNullOrWhiteSpace(lockPath) ? ResolveDefaultLockPath() : lockPath;
    }

    public string LockPath => _lockPath;

    public IReadOnlyList<SoftwareDescriptor> Read()
    {
        lock (_gate)
        {
            return ReadLocked();
        }
    }

    public void Write(IReadOnlyList<SoftwareDescriptor> descriptors)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        lock (_gate)
        {
            WriteLocked(descriptors);
        }
    }

    public IReadOnlyList<SoftwareDescriptor> Upsert(SoftwareDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_gate)
        {
            var items = ReadLocked()
                .Where(existing => existing.Id != descriptor.Id)
                .Append(descriptor)
                .OrderBy(static d => d.Id.FullName, StringComparer.Ordinal)
                .ToArray();
            WriteLocked(items);
            return items;
        }
    }

    public IReadOnlyList<SoftwareDescriptor> Remove(SoftwareId id)
    {
        lock (_gate)
        {
            var items = ReadLocked()
                .Where(existing => existing.Id != id)
                .OrderBy(static d => d.Id.FullName, StringComparer.Ordinal)
                .ToArray();
            WriteLocked(items);
            return items;
        }
    }

    private IReadOnlyList<SoftwareDescriptor> ReadLocked()
    {
        if (!File.Exists(_lockPath)) { return []; }
        var bytes = File.ReadAllBytes(_lockPath);
        if (bytes.Length == 0) { return []; }
        return JsonSerializer.Deserialize(bytes, SoftwareManifestJsonContext.Default.IReadOnlyListSoftwareDescriptor) ?? [];
    }

    private void WriteLocked(IReadOnlyList<SoftwareDescriptor> descriptors)
    {
        var directory = Path.GetDirectoryName(_lockPath);
        if (!string.IsNullOrWhiteSpace(directory)) { System.IO.Directory.CreateDirectory(directory); }
        var tempPath = $"{_lockPath}.{Guid.NewGuid():N}.tmp";
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            descriptors,
            SoftwareManifestJsonContext.Default.IReadOnlyListSoftwareDescriptor);
        using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(payload, 0, payload.Length);
            stream.Flush(flushToDisk: true);
        }
        File.Move(tempPath, _lockPath, overwrite: true);
    }

    public static string ResolveDefaultLockPath()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".intochat", "state", "software.lock");
    }
}
