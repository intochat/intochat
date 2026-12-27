using IntoChat.Sdk.Storage;

namespace IntoChat.Software.Gallery.Contracts;

[GenerateSerializer, Immutable, Alias("gallery.media-item")]
public sealed record GalleryMediaItem(
    [property: Id(0)] StorageUri Uri,
    [property: Id(1)] string FileName,
    [property: Id(2)] string Category,
    [property: Id(3)] string StudioLaunchIntent,
    [property: Id(4)] DateTimeOffset IndexedAtUtc);

[GenerateSerializer, Signal("gallery.indexed")]
public sealed record GalleryIndexed(
    [property: Id(0)] int TotalItems) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IMediaGallery : INeuron
{
    const string TypeName = "gallery.media";
    const string DefaultKey = "default";

    Task<GalleryMediaItem[]> ScanMountsAsync(CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<GalleryMediaItem[]> ListAsync(string? category = null, CancellationToken ct = default);

    Task OnStorageItemChangedAsync(StorageItemChanged change, CancellationToken ct = default);
}

[NeuronAlias("app.gallery"), DefaultNeuronType("app.gallery")]
public interface IGalleryScreen : IntoChat.Sdk.UI.Screens.IScreen;
