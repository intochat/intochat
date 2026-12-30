using IntoChat.Software.Files.Contracts;
using IntoChat.Sdk.Storage;
using Orleans.Runtime;

namespace IntoChat.Software.Files.Internal;

[GenerateSerializer, Alias("files.explorer-state")]
internal sealed class FilesExplorerState
{
    [Id(0)]
    public StorageUri? LastBrowsedUri { get; set; }
}

[GrainType(IFilesExplorer.TypeName)]
internal sealed class FilesExplorer(
    [PersistentState("files-explorer", "brain-state")] IPersistentState<FilesExplorerState> state,
    IStorageMounts mounts,
    TimeProvider? timeProvider = null) : Neuron<FilesExplorerState>(state), IFilesExplorer
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

    public async Task<StorageMountSummary[]> ListMountsAsync(CancellationToken ct = default)
    {
        var list = await mounts.ListAsync(Id.Brain, ct);
        if (list.Count == 0)
        {
            return [];
        }

        return await Task.WhenAll(list.Select(m => DescribeMountAsync(m, ct)));
    }

    private static async Task<StorageMountSummary> DescribeMountAsync(StorageMount mount, CancellationToken ct)
    {
        var descriptor = await mount.Storage.Describe(ct);
        return new StorageMountSummary(
            mount.ConnectionKey,
            mount.Label,
            StorageUri.For(mount.Label, string.Empty),
            descriptor.Kind,
            descriptor.Flags);
    }

    public async Task<Page<Item>> BrowseAsync(StorageUri folderUri, ListQuery query, CancellationToken ct = default)
    {
        var (mount, relativePath) = await ResolveMountAsync(folderUri, ct);
        State.LastBrowsedUri = folderUri;
        return await mount.Storage.List(new ItemId(relativePath), query, ct);
    }

    public async Task<StorageRef> CopyAcrossMountsAsync(
        StorageUri source,
        StorageUri targetFolder,
        string? newName = null,
        CancellationToken ct = default)
    {
        var (sourceMount, sourcePath) = await ResolveMountAsync(source, ct);
        var (targetMount, targetFolderPath) = await ResolveMountAsync(targetFolder, ct);

        var content = await sourceMount.Storage.Read(new ItemId(sourcePath), null, ct);
        var fileName = !string.IsNullOrWhiteSpace(newName)
            ? newName.Trim()
            : Path.GetFileName(sourcePath.TrimEnd('/'));
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("Source URI must include a file name.", nameof(source));
        }

        var plan = WritePlan.WriteFile(
            new ItemId(targetFolderPath),
            fileName,
            content.Bytes,
            ConflictPolicy.Overwrite);
        await targetMount.Storage.Write(plan, ct);

        var combinedTarget = string.IsNullOrEmpty(targetFolderPath)
            ? fileName
            : $"{targetFolderPath.TrimEnd('/')}/{fileName}";
        var targetUri = StorageUri.For(targetMount.Label, combinedTarget);

        await Save(State, [new StorageItemChanged(targetUri, ItemKind.File, StorageChangeKind.Created, _clock.GetUtcNow())]);
        return new StorageRef(targetUri, MediaType: content.MediaType);
    }

    public Task<AppLaunchIntent> ResolveOpenIntentAsync(StorageUri fileUri, CancellationToken ct = default)
    {
        var assoc = FileAssociationCatalog.Resolve(fileUri.Value);
        var software = assoc.IconAsset.StartsWith("assets/brands/artcraft/", StringComparison.OrdinalIgnoreCase)
            ? $"artcraft/{assoc.AppId}"
            : $"intochat/{assoc.AppId}";
        var mediaType = GuessMediaType(fileUri.Value);
        return Task.FromResult(new AppLaunchIntent(fileUri, software, mediaType));
    }

    private static string GuessMediaType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".md" => "text/markdown",
        ".txt" => "text/plain",
        ".json" => "application/json",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        ".wav" => "audio/wav",
        ".mp3" or ".m4a" => "audio/mpeg",
        ".mp4" => "video/mp4",
        ".webm" => "video/webm",
        ".xlsx" or ".xls" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".csv" => "text/csv",
        ".pdf" => "application/pdf",
        ".figcraft" => "application/vnd.intochat.figcraft",
        ".ecproj" => "application/vnd.intochat.ecproj",
        ".lottie" => "application/zip",
        ".deckcraft" or ".pptx" => "application/vnd.intochat.deckcraft",
        ".wordcraft" or ".docx" => "application/vnd.intochat.wordcraft",
        _ => "application/octet-stream",
    };

    private async Task<(StorageMount Mount, string RelativePath)> ResolveMountAsync(StorageUri uri, CancellationToken ct)
    {
        var raw = uri.Value ?? string.Empty;
        const string scheme = "storage://";
        if (!raw.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"StorageUri '{raw}' must start with 'storage://'.", nameof(uri));
        }

        var remainder = raw[scheme.Length..];
        var slashIndex = remainder.IndexOf('/');
        var mountLabel = slashIndex >= 0 ? remainder[..slashIndex] : remainder;
        var relativePath = slashIndex >= 0 ? remainder[(slashIndex + 1)..] : string.Empty;

        var list = await mounts.ListAsync(Id.Brain, ct);
        var match = list.FirstOrDefault(m => string.Equals(m.Label, mountLabel, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Storage mount '{mountLabel}' was not found.");

        return (match, relativePath);
    }
}
