using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Resolved static asset stream from a remote ArtCraft WASM bundle store (Azure Blob Storage).
/// </summary>
public sealed record ArtCraftWebAsset(Stream Content, string? ContentEncoding = null);

/// <summary>
/// Abstraction for reading ArtCraft studio WASM bundles from a remote store (Azure Blob Storage)
/// so the OS Kernel streams precompressed <c>.wasm</c>/<c>.js</c> assets same-origin without baking bundles into the image.
/// </summary>
public interface IArtCraftWebBundleStore
{
    /// <summary>Reads the studio's <c>index.html</c> from the remote store, or <see langword="null"/> if not present.</summary>
    Task<string?> ReadIndexHtmlAsync(ArtCraftAppDescriptor descriptor, CancellationToken ct = default);

    /// <summary>Opens a studio asset stream from the remote store, or <see langword="null"/> if not found.</summary>
    Task<ArtCraftWebAsset?> OpenAssetAsync(
        ArtCraftAppDescriptor descriptor,
        string assetPath,
        string? acceptEncoding,
        CancellationToken ct = default);
}
