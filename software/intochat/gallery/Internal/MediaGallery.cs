using IntoChat.Software.Gallery.Contracts;
using IntoChat.Sdk.Storage;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Gallery.Internal;

[GenerateSerializer, Alias("intochat.gallery.media-state")]
internal sealed record MediaGalleryState
{
    [Id(0)] public GalleryMediaItem[] Items { get; init; } = [];
}

[GrainType(IMediaGallery.TypeName)]
internal sealed class MediaGallery(
    [PersistentState("media-gallery", "brain-state")] IPersistentState<MediaGalleryState> state,
    TimeProvider clock,
    IStorageMounts? storageMounts = null) : Neuron<MediaGalleryState>(state), IMediaGallery
{
    protected override async Task Save(MediaGalleryState next, IReadOnlyList<Signal> signals)
    {
        await base.Save(next, signals);
        if (Services.GetService<IGrainSignalSink>() is { } sink)
        {
            for (var i = 0; i < signals.Count; i++)
            {
                await sink.PublishAsync(Id, signals[i], ephemeral: false);
            }
        }
    }

    public async Task<GalleryMediaItem[]> ScanMountsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var mountsService = storageMounts ?? Services.GetService<IStorageMounts>();
        if (mountsService is null)
        {
            return State.Items;
        }

        var now = clock.GetUtcNow();
        var indexed = new Dictionary<string, GalleryMediaItem>(StringComparer.OrdinalIgnoreCase);
        var mounts = await mountsService.ListAsync(Id.Brain, ct);
        foreach (var mount in mounts)
        {
            var roots = await mount.Storage.Roots(ct);
            foreach (var root in roots)
            {
                await CollectAsync(mount.Label, mount.Storage, root.Id, indexed, now, ct);
            }
        }

        var items = indexed.Values.OrderBy(i => i.FileName, StringComparer.OrdinalIgnoreCase).ToArray();
        await Save(State with { Items = items }, new GalleryIndexed(items.Length));
        return items;
    }

    public Task<GalleryMediaItem[]> ListAsync(string? category = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var items = string.IsNullOrWhiteSpace(category)
            ? State.Items
            : State.Items.Where(i => string.Equals(i.Category, category, StringComparison.OrdinalIgnoreCase)).ToArray();
        return Task.FromResult(items);
    }

    public async Task OnStorageItemChangedAsync(StorageItemChanged change, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(change);

        if (change.Change == StorageChangeKind.Deleted)
        {
            var remaining = State.Items
                .Where(i => !string.Equals(i.Uri.Value, change.Uri.Value, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            await Save(State with { Items = remaining }, new GalleryIndexed(remaining.Length));
            return;
        }

        if (change.Kind != ItemKind.File)
        {
            return;
        }

        var fileName = ExtractFileName(change.Uri.Value);
        if (!TryClassify(fileName, out var category, out var studioIntent))
        {
            return;
        }

        var entry = new GalleryMediaItem(change.Uri, fileName, category, studioIntent, change.OccurredAtUtc);
        var next = State.Items
            .Where(i => !string.Equals(i.Uri.Value, change.Uri.Value, StringComparison.OrdinalIgnoreCase))
            .Append(entry)
            .OrderBy(i => i.FileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        await Save(State with { Items = next }, new GalleryIndexed(next.Length));
    }

    private static async Task CollectAsync(
        string mountLabel,
        IStorage storage,
        ItemId folderId,
        Dictionary<string, GalleryMediaItem> target,
        DateTimeOffset now,
        CancellationToken ct)
    {
        string? cursor = null;
        do
        {
            var page = await storage.List(folderId, new ListQuery(Cursor: cursor, PageSize: 100), ct);
            foreach (var item in page.Items)
            {
                if (item.Kind == ItemKind.Folder)
                {
                    await CollectAsync(mountLabel, storage, item.Id, target, now, ct);
                    continue;
                }

                if (!TryClassify(item.Name, out var category, out var studioIntent))
                {
                    continue;
                }

                var uri = item.Id.Value.StartsWith("storage://", StringComparison.OrdinalIgnoreCase)
                    ? new StorageUri(item.Id.Value)
                    : StorageUri.For(mountLabel, item.Name);

                target[uri.Value] = new GalleryMediaItem(uri, item.Name, category, studioIntent, now);
            }

            cursor = page.NextCursor;
        }
        while (!string.IsNullOrEmpty(cursor));
    }

    private static string ExtractFileName(string uri)
    {
        var idx = uri.LastIndexOf('/');
        return idx >= 0 && idx + 1 < uri.Length ? uri[(idx + 1)..] : uri;
    }

    private static bool TryClassify(string fileName, out string category, out string studioIntent)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        switch (ext)
        {
            case ".psd" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".svg":
                category = "Images & Design";
                studioIntent = "artcraft/pixelcraft";
                return true;
            case ".glb" or ".gltf" or ".obj" or ".stl" or ".step":
                category = "3D & CAD";
                studioIntent = "artcraft/solidcraft";
                return true;
            case ".mp4" or ".mov" or ".webm" or ".mp3" or ".wav" or ".flac":
                category = "Video & Audio";
                studioIntent = "artcraft/filmcraft";
                return true;
            default:
                category = string.Empty;
                studioIntent = string.Empty;
                return false;
        }
    }
}
