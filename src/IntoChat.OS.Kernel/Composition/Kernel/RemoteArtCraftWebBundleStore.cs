#if INTOCHAT_OS_AZURE_STORAGE
using System.Collections.Concurrent;
using Azure;
using Azure.Storage.Blobs;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Composition.Kernel;

internal sealed class RemoteArtCraftWebBundleStore(
    IServiceProvider services,
    IOptions<ArtCraftModuleOptions> options,
    ILogger<RemoteArtCraftWebBundleStore> logger) : IArtCraftWebBundleStore
{
    private const string SnippetsPrefix = "snippets/";
    private readonly ConcurrentDictionary<string, string> _indexCache = new(StringComparer.OrdinalIgnoreCase);

    public async Task<string?> ReadIndexHtmlAsync(ArtCraftAppDescriptor descriptor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (string.IsNullOrWhiteSpace(descriptor.WebReleaseVersion)) { return null; }

        var cacheKey = $"{descriptor.Id}-{descriptor.WebReleaseVersion}";
        if (_indexCache.TryGetValue(cacheKey, out var cached)) { return cached; }
        if (GetContainer() is not { } container) { return null; }
        return await DownloadIndexHtmlAsync(container, descriptor.Id, cacheKey, ct).ConfigureAwait(false);
    }

    private async Task<string?> DownloadIndexHtmlAsync(BlobContainerClient container, string studioId, string cacheKey, CancellationToken ct)
    {
        var blob = container.GetBlobClient($"{cacheKey}/index.html");
        try
        {
            var download = await blob.DownloadContentAsync(ct).ConfigureAwait(false);
            var html = download.Value.Content.ToString();
            _indexCache[cacheKey] = html;
            return html;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            logger.LogDebug(ex, "{Studio} index.html was not uploaded to '{Container}' yet.", studioId, container.Name);
            return null;
        }
        catch (RequestFailedException ex)
        {
            logger.LogWarning(ex, "Failed to read {Studio} index.html from Azure Blob container '{Container}'.", studioId, container.Name);
            return null;
        }
    }

    public async Task<ArtCraftWebAsset?> OpenAssetAsync(
        ArtCraftAppDescriptor descriptor, string assetPath, string? acceptEncoding, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (string.IsNullOrWhiteSpace(descriptor.WebReleaseVersion) || string.IsNullOrWhiteSpace(assetPath)) { return null; }
        if (GetContainer() is not { } container) { return null; }

        var prefix = $"{descriptor.Id}-{descriptor.WebReleaseVersion}";
        foreach (var candidate in CandidateRelativePaths(assetPath))
        {
            foreach (var (suffix, encoding) in PreferredEncodings(candidate, acceptEncoding))
            {
                if (await TryOpenAssetBlobAsync(container, $"{prefix}/{candidate}{suffix}", encoding, ct).ConfigureAwait(false) is { } asset)
                {
                    return asset;
                }
            }
        }

        return null;
    }

    private async Task<ArtCraftWebAsset?> TryOpenAssetBlobAsync(BlobContainerClient container, string blobName, string? encoding, CancellationToken ct)
    {
        var blob = container.GetBlobClient(blobName);
        try
        {
            return new ArtCraftWebAsset(await blob.OpenReadAsync(cancellationToken: ct).ConfigureAwait(false), encoding);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            logger.LogDebug(ex, "Blob asset '{BlobName}' not present in container.", blob.Name);
            return null;
        }
        catch (RequestFailedException ex)
        {
            logger.LogDebug(ex, "Blob read failed for {BlobName}.", blob.Name);
            return null;
        }
    }

    private BlobContainerClient? GetContainer()
    {
        var client = services.GetKeyedService<BlobServiceClient>(IntoChatOSNames.GrainState);
        var containerName = string.IsNullOrWhiteSpace(options.Value.WebBlobContainer)
            ? "artcraft-web"
            : options.Value.WebBlobContainer.Trim();
        return client?.GetBlobContainerClient(containerName);
    }

    private static IEnumerable<string> CandidateRelativePaths(string assetPath)
    {
        var relative = assetPath.Replace('\\', '/').TrimStart('/');
        if (relative.Length == 0) { yield break; }
        yield return relative;

        var nested = relative.IndexOf("/" + SnippetsPrefix, StringComparison.Ordinal);
        if (nested > 0)
        {
            yield return relative[(nested + 1)..];
        }
    }

    private static IEnumerable<(string Suffix, string? Encoding)> PreferredEncodings(string relativePath, string? acceptEncoding)
    {
        if (!string.IsNullOrWhiteSpace(acceptEncoding)
            && !relativePath.Contains(".part-", StringComparison.OrdinalIgnoreCase))
        {
            if (acceptEncoding.Contains("br", StringComparison.OrdinalIgnoreCase))
            {
                yield return (".br", "br");
            }
            if (acceptEncoding.Contains("gzip", StringComparison.OrdinalIgnoreCase))
            {
                yield return (".gz", "gzip");
            }
        }

        yield return (string.Empty, null);
    }
}
#else
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Kernel.Composition.Kernel;

internal sealed class RemoteArtCraftWebBundleStore : IArtCraftWebBundleStore
{
    public Task<string?> ReadIndexHtmlAsync(ArtCraftAppDescriptor descriptor, CancellationToken ct = default)
        => Task.FromResult<string?>(null);

    public Task<ArtCraftWebAsset?> OpenAssetAsync(
        ArtCraftAppDescriptor descriptor, string assetPath, string? acceptEncoding, CancellationToken ct = default)
        => Task.FromResult<ArtCraftWebAsset?>(null);
}
#endif
