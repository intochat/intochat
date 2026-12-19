using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Modules.Apps;

public sealed record ArtCraftWebAsset(Stream Content, string? ContentEncoding = null);

public interface IArtCraftWebBundleStore
{
    Task<string?> ReadIndexHtmlAsync(ArtCraftAppDescriptor descriptor, CancellationToken ct = default);

    Task<ArtCraftWebAsset?> OpenAssetAsync(
        ArtCraftAppDescriptor descriptor,
        string assetPath,
        string? acceptEncoding,
        CancellationToken ct = default);
}
