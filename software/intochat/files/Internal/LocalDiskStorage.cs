using IntoChat.Software.Files.Contracts;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Telemetry;
using Microsoft.Extensions.Options;
using Orleans.Runtime;

namespace IntoChat.Software.Files.Internal;

[GenerateSerializer, Alias("files.local-disk-mount-state")]
internal sealed class LocalDiskMountState
{
    [Id(0)]
    public List<string> ConsentedRoots { get; set; } = [];
}

[GrainType(ILocalDiskStorage.TypeName)]
internal sealed class LocalDiskStorage(
    [PersistentState("local-disk", "brain-state")] IPersistentState<LocalDiskMountState> state,
    IOptions<FilesOptions>? options = null,
    TimeProvider? timeProvider = null,
    ILocalFolderLeaseBroker? leaseBroker = null) : Neuron<LocalDiskMountState>(state), ILocalDiskStorage
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly ILocalFolderLeaseBroker? _leaseBroker = leaseBroker;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (State.ConsentedRoots.Count == 0 && options?.Value.DefaultConsentedRoots is { Length: > 0 } defaults)
        {
            await ConfigureRootsAsync(defaults, cancellationToken);
        }
    }

    public async Task ConfigureRootsAsync(string[] consentedRoots, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(consentedRoots);
        HardDenyList.RegisterSegments(".intochat");
        State.ConsentedRoots = consentedRoots
            .Where(static r => !string.IsNullOrWhiteSpace(r))
            .Select(PathConfinement.Normalize)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (_leaseBroker is not null)
        {
            foreach (var root in State.ConsentedRoots)
            {
                await _leaseBroker.AllowRootAsync(Id.Brain, root, ct);
            }
        }

        await Save(State, []);
    }

    private async Task<IReadOnlyList<string>> GetEffectiveRootsAsync(CancellationToken ct)
    {
        if (_leaseBroker is null)
        {
            return State.ConsentedRoots;
        }

        try
        {
            var brokerRoots = await _leaseBroker.ListRootsAsync(Id.Brain, ct);
            if (brokerRoots.Length == 0)
            {
                return State.ConsentedRoots;
            }

            return brokerRoots
                .Concat(State.ConsentedRoots)
                .Where(static r => !string.IsNullOrWhiteSpace(r))
                .Select(PathConfinement.Normalize)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return State.ConsentedRoots;
        }
    }

    public Task<StorageDescriptor> Describe(CancellationToken ct = default)
        => Task.FromResult(new StorageDescriptor(
            "Local Disk",
            "local-disk",
            Quota.Unknown,
            ItemFlags.Read | ItemFlags.Write | ItemFlags.Delete | ItemFlags.Rename | ItemFlags.Move | ItemFlags.Copy | ItemFlags.CreateFolder));

    public async Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
    {
        HardDenyList.RegisterSegments(".intochat");
        var roots = await GetEffectiveRootsAsync(ct);
        var items = roots
            .Select(root =>
            {
                var resolved = PathConfinement.Resolve(roots, root);
                var name = FormatRootDisplayName(resolved);

                return new Item(
                    new ItemId(resolved),
                    name,
                    ItemKind.Folder,
                    0,
                    Directory.Exists(resolved) ? new DateTimeOffset(Directory.GetLastWriteTimeUtc(resolved), TimeSpan.Zero) : null,
                    ItemFlags.Read | ItemFlags.Write | ItemFlags.CreateFolder);
            })
            .ToArray();
        return items;
    }

    private static string FormatRootDisplayName(string resolved)
    {
        var name = Path.GetFileName(resolved);
        if (!string.IsNullOrEmpty(name))
        {
            return name;
        }

        if (OperatingSystem.IsMacOS() && string.Equals(resolved, "/", StringComparison.Ordinal))
        {
            try
            {
                var macRoot = new DriveInfo("/");
                if (macRoot.IsReady
                    && !string.IsNullOrWhiteSpace(macRoot.VolumeLabel)
                    && !string.Equals(macRoot.VolumeLabel, "/", StringComparison.Ordinal))
                {
                    return macRoot.VolumeLabel;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                _ = ex;
            }

            return "Macintosh HD";
        }

        try
        {
            var drive = new DriveInfo(resolved);
            if (drive.IsReady)
            {
                var letter = resolved.TrimEnd('\\', '/');
                return string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? $"Local Disk ({letter})"
                    : $"{drive.VolumeLabel} ({letter})";
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            _ = ex;
        }

        return resolved;
    }

    public async Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
    {
        var roots = await GetEffectiveRootsAsync(ct);
        var fullDir = ResolveAllowed(roots, folder.Value);
        if (!Directory.Exists(fullDir))
        {
            return new Page<Item>([], null);
        }

        var pageSize = query.PageSize is > 0 ? query.PageSize : 100;
        var entries = new List<Item>();
        foreach (var entry in Directory.EnumerateFileSystemEntries(fullDir))
        {
            ct.ThrowIfCancellationRequested();
            var entryName = Path.GetFileName(entry);
            if (OperatingSystem.IsMacOS()
                && (entryName.StartsWith('.') || string.Equals(entryName, "Icon\r", StringComparison.Ordinal)))
            {
                continue;
            }

            try
            {
                var confined = PathConfinement.Resolve(roots, entry);
                entries.Add(ToItem(confined));
            }
            catch (ConfinementDenied)
            {
                // Skip hard-denied entries such as .ssh or .intochat when listing a folder.
            }
        }

        var ordered = entries
            .OrderBy(static i => i.Kind == ItemKind.Folder ? 0 : 1)
            .ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase)
            .Take(pageSize)
            .ToArray();

        return new Page<Item>(ordered, null);
    }

    public async Task<Item> Stat(ItemId id, CancellationToken ct = default)
    {
        var roots = await GetEffectiveRootsAsync(ct);
        var full = ResolveAllowed(roots, id.Value);
        return ToItem(full);
    }

    // Never more than the file still holds, nor than one array can hold: a longer answer is cut, and the caller asks for the rest.
    internal static int BytesToRead(long? requested, long remaining)
        => (int)Math.Clamp(requested ?? 64 * 1024 * 1024, 0, Math.Min(remaining, Array.MaxLength));

    public async Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
    {
        var roots = await GetEffectiveRootsAsync(ct);
        var full = ResolveAllowed(roots, id.Value);
        using var handle = File.OpenHandle(full, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.Asynchronous);
        var totalLen = RandomAccess.GetLength(handle);
        var offset = range is { } r ? Math.Clamp(r.Offset, 0, totalLen) : 0;
        var toRead = BytesToRead(range?.Length, totalLen - offset);

        byte[] bytes;
        if (toRead <= 0)
        {
            bytes = [];
        }
        else
        {
            bytes = GC.AllocateUninitializedArray<byte>(toRead);
            var totalRead = 0;
            while (totalRead < toRead)
            {
                var n = await RandomAccess.ReadAsync(handle, bytes.AsMemory(totalRead, toRead - totalRead), offset + totalRead, ct);
                if (n == 0) { break; }
                totalRead += n;
            }

            if (totalRead < toRead)
            {
                bytes = bytes[..totalRead];
            }
        }

        if (bytes.Length > 0)
        {
            IntoChatTelemetry.StorageIoBytes.Add(bytes.Length, new KeyValuePair<string, object?>("source", "local"));
        }

        return new Content(bytes, GuessMediaType(full), totalLen);
    }

    public async Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        HardDenyList.RegisterSegments(".intochat");

        StorageUri changedUri;
        ItemKind changedKind;
        StorageChangeKind changeKind;

        switch (plan.Kind)
        {
            case WriteKind.CreateFolder:
                {
                    var target = ResolveCreate(plan.TargetFolder?.Value ?? string.Empty, plan.Name ?? string.Empty);
                    Directory.CreateDirectory(target);
                    changedUri = StorageUri.For("local", ToRelative(target));
                    changedKind = ItemKind.Folder;
                    changeKind = StorageChangeKind.Created;
                    break;
                }
            case WriteKind.WriteFile:
                {
                    var target = ResolveCreate(plan.TargetFolder?.Value ?? string.Empty, plan.Name ?? string.Empty);
                    var parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }

                    var payload = plan.Inline ?? ReadOnlyMemory<byte>.Empty;
                    var existed = File.Exists(target);
                    await File.WriteAllBytesAsync(target, payload.ToArray(), ct);
                    if (payload.Length > 0)
                    {
                        IntoChatTelemetry.StorageIoBytes.Add(payload.Length, new KeyValuePair<string, object?>("source", "local"));
                    }
                    changedUri = StorageUri.For("local", ToRelative(target));
                    changedKind = ItemKind.File;
                    changeKind = existed ? StorageChangeKind.Modified : StorageChangeKind.Created;
                    break;
                }
            case WriteKind.Delete:
                {
                    var target = ResolveAllowed(plan.Source?.Value ?? string.Empty);
                    var isDir = Directory.Exists(target);
                    if (isDir)
                    {
                        Directory.Delete(target, recursive: true);
                    }
                    else if (File.Exists(target))
                    {
                        File.Delete(target);
                    }

                    changedUri = StorageUri.For("local", ToRelative(target));
                    changedKind = isDir ? ItemKind.Folder : ItemKind.File;
                    changeKind = StorageChangeKind.Deleted;
                    break;
                }
            case WriteKind.Rename:
                {
                    var source = ResolveAllowed(plan.Source?.Value ?? string.Empty);
                    var parent = Path.GetDirectoryName(source) ?? throw new ConfinementDenied(ConfinementReason.Outside);
                    var target = ResolveCreate(parent, plan.Name ?? string.Empty);
                    var isDir = Directory.Exists(source);
                    if (isDir)
                    {
                        Directory.Move(source, target);
                    }
                    else
                    {
                        File.Move(source, target, overwrite: plan.Conflict == ConflictPolicy.Overwrite);
                    }

                    changedUri = StorageUri.For("local", ToRelative(target));
                    changedKind = isDir ? ItemKind.Folder : ItemKind.File;
                    changeKind = StorageChangeKind.Renamed;
                    break;
                }
            case WriteKind.Move:
                {
                    var source = ResolveAllowed(plan.Source?.Value ?? string.Empty);
                    var name = plan.Name ?? Path.GetFileName(source);
                    var target = ResolveCreate(plan.TargetFolder?.Value ?? string.Empty, name);
                    var isDir = Directory.Exists(source);
                    if (isDir)
                    {
                        Directory.Move(source, target);
                    }
                    else
                    {
                        File.Move(source, target, overwrite: plan.Conflict == ConflictPolicy.Overwrite);
                    }

                    changedUri = StorageUri.For("local", ToRelative(target));
                    changedKind = isDir ? ItemKind.Folder : ItemKind.File;
                    changeKind = StorageChangeKind.Modified;
                    break;
                }
            case WriteKind.Copy:
                {
                    var source = ResolveAllowed(plan.Source?.Value ?? string.Empty);
                    var name = plan.Name ?? Path.GetFileName(source);
                    var target = ResolveCreate(plan.TargetFolder?.Value ?? string.Empty, name);
                    File.Copy(source, target, overwrite: plan.Conflict == ConflictPolicy.Overwrite);
                    changedUri = StorageUri.For("local", ToRelative(target));
                    changedKind = ItemKind.File;
                    changeKind = StorageChangeKind.Created;
                    break;
                }
            default:
                throw new NotSupportedException($"Unsupported write kind '{plan.Kind}'.");
        }

        await Save(State, [new StorageItemChanged(changedUri, changedKind, changeKind, _clock.GetUtcNow())]);
        return new OperationId($"local-{Guid.NewGuid():N}");
    }

    public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default)
    {
        HardDenyList.RegisterSegments(".intochat");
        var matches = new List<Item>();
        var term = query.Text ?? string.Empty;
        var limit = query.PageSize is > 0 ? query.PageSize : 50;

        foreach (var root in State.ConsentedRoots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var entry in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                if (matches.Count >= limit)
                {
                    break;
                }

                try
                {
                    var confined = PathConfinement.Resolve(State.ConsentedRoots, entry);
                    var name = Path.GetFileName(confined);
                    if (string.IsNullOrEmpty(term) || name.Contains(term, StringComparison.OrdinalIgnoreCase))
                    {
                        matches.Add(ToItem(confined));
                    }
                }
                catch (ConfinementDenied)
                {
                    // Skip hard-denied entries.
                }
            }
        }

        return Task.FromResult(new Page<Item>(matches.ToArray(), null));
    }

    public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default)
    {
        var full = ResolveAllowed(id.Value);
        var root = PathConfinement.Containing(State.ConsentedRoots, full);
        var ancestors = new List<Item>();
        var current = Path.GetDirectoryName(full);
        while (!string.IsNullOrEmpty(current) && PathConfinement.IsInside(current, root))
        {
            ancestors.Add(ToItem(current));
            if (string.Equals(PathConfinement.Normalize(current), PathConfinement.Normalize(root), StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = Path.GetDirectoryName(current);
        }

        ancestors.Reverse();
        return Task.FromResult<IReadOnlyList<Item>>(ancestors);
    }

    public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
    {
        var full = ResolveAllowed(item.Value);
        var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        if (range is { Offset: > 0 } r)
        {
            stream.Seek(r.Offset, SeekOrigin.Begin);
        }

        var info = new FileInfo(full);
        return Task.FromResult(new StorageReadStream(
            stream,
            range?.Length ?? info.Length,
            GuessMediaType(full),
            null,
            canSeek: true,
            new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)));
    }

    public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var target = ResolveCreate(plan.TargetFolder?.Value ?? string.Empty, plan.Name ?? string.Empty);
        var parent = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        var tempPath = $"{target}.{Guid.NewGuid():N}.tmp";
        var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        return Task.FromResult<StorageWriteStream>(new LocalFileWriteStream(stream, tempPath, target, plan.Conflict == ConflictPolicy.Overwrite));
    }

    private string ResolveAllowed(IReadOnlyList<string> roots, string rawPath)
    {
        HardDenyList.RegisterSegments(".intochat");
        var normalized = StripStoragePrefix(rawPath);
        return PathConfinement.Resolve(roots, normalized);
    }

    private string ResolveAllowed(string rawPath)
        => ResolveAllowed(State.ConsentedRoots, rawPath);

    private string ResolveCreate(string rawParent, string name)
    {
        HardDenyList.RegisterSegments(".intochat");
        var parent = StripStoragePrefix(rawParent);
        if (string.IsNullOrEmpty(parent) && State.ConsentedRoots.Count > 0)
        {
            parent = State.ConsentedRoots[0];
        }

        return PathConfinement.ResolveForCreate(State.ConsentedRoots, parent, name, PathConfinement.Current);
    }

    private static string StripStoragePrefix(string value)
    {
        const string prefix = "storage://local/";
        if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return value[prefix.Length..];
        }

        return value;
    }

    private string ToRelative(string fullPath)
    {
        var root = PathConfinement.Containing(State.ConsentedRoots, fullPath);
        var rel = Path.GetRelativePath(root, fullPath).Replace('\\', '/');
        return rel == "." ? string.Empty : rel;
    }

    private static Item ToItem(string fullPath)
    {
        var isDir = Directory.Exists(fullPath);
        if (isDir)
        {
            var di = new DirectoryInfo(fullPath);
            return new Item(
                new ItemId(fullPath),
                di.Name,
                ItemKind.Folder,
                0,
                new DateTimeOffset(di.LastWriteTimeUtc, TimeSpan.Zero),
                ItemFlags.Read | ItemFlags.Write | ItemFlags.Delete | ItemFlags.Rename | ItemFlags.CreateFolder);
        }

        var fi = new FileInfo(fullPath);
        return new Item(
            new ItemId(fullPath),
            fi.Name,
            ItemKind.File,
            fi.Exists ? fi.Length : 0,
            fi.Exists ? new DateTimeOffset(fi.LastWriteTimeUtc, TimeSpan.Zero) : null,
            ItemFlags.Read | ItemFlags.Write | ItemFlags.Delete | ItemFlags.Rename | ItemFlags.Copy | ItemFlags.Move);
    }

    private static string GuessMediaType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".md" => "text/markdown",
        ".txt" => "text/plain",
        ".json" => "application/json",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".pdf" => "application/pdf",
        ".wav" => "audio/wav",
        ".mp3" => "audio/mpeg",
        _ => "application/octet-stream",
    };

    private sealed class LocalFileWriteStream(FileStream stream, string tempPath, string targetPath, bool overwrite)
        : StorageWriteStream(stream)
    {
        protected override async Task<ItemId> CommitCore(CancellationToken ct)
        {
            await stream.FlushAsync(ct);
            await stream.DisposeAsync();
            File.Move(tempPath, targetPath, overwrite);
            return new ItemId(targetPath);
        }

        protected override async Task AbortCore(CancellationToken ct)
        {
            await stream.DisposeAsync();
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }
}
