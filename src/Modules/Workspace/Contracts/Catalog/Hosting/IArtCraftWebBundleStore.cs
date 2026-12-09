using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Resolved static asset stream from a remote ArtCraft WASM bundle store (CDN or Azure Blob Storage).
/// </summary>
public sealed record ArtCraftWebAsset(Stream Content, string? ContentEncoding = null);

/// <summary>
/// Abstraction for reading ArtCraft studio WASM bundles from a remote store (CDN or Azure Blob Storage)
/// so the OS Kernel acts as a thin VFS/bridge proxy without baking or downloading bundles to local disk.
/// </summary>
public interface IArtCraftWebBundleStore
{
    /// <summary>
    /// Returns the base URL (<c>{cdnBase}/{id}-{version}/</c>) when assets should be loaded directly by the browser from a public CDN.
    /// Returns <see langword="null"/> when assets are streamed through the Kernel (e.g. private Azure Blob Storage).
    /// </summary>
    string? ResolvePublicBaseHref(ArtCraftAppDescriptor descriptor);

    /// <summary>Reads the studio's <c>index.html</c> from the remote store, or <see langword="null"/> if not present.</summary>
    Task<string?> ReadIndexHtmlAsync(ArtCraftAppDescriptor descriptor, CancellationToken ct = default);

    /// <summary>Opens a studio asset stream from the remote store, or <see langword="null"/> if not found.</summary>
    Task<ArtCraftWebAsset?> OpenAssetAsync(
        ArtCraftAppDescriptor descriptor,
        string assetPath,
        string? acceptEncoding,
        CancellationToken ct = default);
}
