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

        var tasks = new Task<StorageMountSummary>[list.Count];
        for (var i = 0; i < list.Count; i++)
        {
            tasks[i] = DescribeMountAsync(list[i], ct);
        }

        return await Task.WhenAll(tasks);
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
        await Save(State, []);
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
        var ext = Path.GetExtension(fileUri.Value).ToLowerInvariant();
        var (software, mediaType) = ext switch
        {
            ".md" or ".txt" => ("intochat/notes", ext == ".md" ? "text/markdown" : "text/plain"),
            ".png" or ".jpg" or ".jpeg" or ".webp" => ("intochat/gallery", $"image/{ext.TrimStart('.')}"),
            ".wav" or ".mp3" or ".m4a" => ("intochat/notes", "audio/mpeg"),
            ".xlsx" or ".xls" or ".csv" or ".gridcraft" => ("artcraft/gridcraft", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
            ".figcraft" => ("artcraft/figcraft", "application/vnd.intochat.figcraft"),
            ".pdf" => ("artcraft/pdfcraft", "application/pdf"),
            ".deckcraft" or ".pptx" => ("artcraft/deckcraft", "application/vnd.intochat.deckcraft"),
            _ => (assoc.AppId == "files" ? "intochat/files" : $"intochat/{assoc.AppId}", "application/octet-stream"),
        };

        return Task.FromResult(new AppLaunchIntent(fileUri, software, mediaType));
    }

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
