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

/// <summary>
/// Serves ArtCraft WASM bundles from either a public CDN (<see cref="ArtCraftModuleOptions.WebCdnBaseUrl"/>)
/// or the private <c>artcraft-web</c> Azure Blob container via the platform's managed-identity <see cref="BlobServiceClient"/>.
/// </summary>
internal sealed class RemoteArtCraftWebBundleStore(
    IServiceProvider services,
    IOptions<ArtCraftModuleOptions> options,
    IHttpClientFactory httpClientFactory,
    ILogger<RemoteArtCraftWebBundleStore> logger) : IArtCraftWebBundleStore
{
    private const string SnippetsPrefix = "snippets/";
    private readonly ConcurrentDictionary<string, string> _indexCache = new(StringComparer.OrdinalIgnoreCase);

    public string? ResolvePublicBaseHref(ArtCraftAppDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (string.IsNullOrWhiteSpace(descriptor.WebReleaseVersion)) { return null; }
        var cdn = options.Value.WebCdnBaseUrl;
        return string.IsNullOrWhiteSpace(cdn)
            ? null
            : $"{cdn.Trim().TrimEnd('/')}/{descriptor.Id}-{descriptor.WebReleaseVersion}/";
    }

    public async Task<string?> ReadIndexHtmlAsync(ArtCraftAppDescriptor descriptor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (string.IsNullOrWhiteSpace(descriptor.WebReleaseVersion)) { return null; }

        var cacheKey = $"{descriptor.Id}-{descriptor.WebReleaseVersion}";
        if (_indexCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        if (ResolvePublicBaseHref(descriptor) is { } cdnBase)
        {
            try
            {
                using var client = httpClientFactory.CreateClient("artcraft-cdn");
                using var response = await client.GetAsync($"{cdnBase}index.html", ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var html = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    _indexCache[cacheKey] = html;
                    return html;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Failed to fetch {Studio} index.html from CDN {BaseUrl}.", descriptor.Id, cdnBase);
            }
        }

        if (GetContainer() is { } container)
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
                // Not uploaded to Azure Blob for this version yet.
            }
            catch (RequestFailedException ex)
            {
                logger.LogWarning(ex, "Failed to read {Studio} index.html from Azure Blob container '{Container}'.", descriptor.Id, container.Name);
            }
        }

        return null;
    }

    public async Task<ArtCraftWebAsset?> OpenAssetAsync(
        ArtCraftAppDescriptor descriptor,
        string assetPath,
        string? acceptEncoding,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (string.IsNullOrWhiteSpace(descriptor.WebReleaseVersion) || string.IsNullOrWhiteSpace(assetPath))
        {
            return null;
        }

        var container = GetContainer();
        if (container is null) { return null; }

        var prefix = $"{descriptor.Id}-{descriptor.WebReleaseVersion}";
        foreach (var candidate in CandidateRelativePaths(assetPath))
        {
            foreach (var (suffix, encoding) in PreferredEncodings(candidate, acceptEncoding))
            {
                var blob = container.GetBlobClient($"{prefix}/{candidate}{suffix}");
                try
                {
                    var stream = await blob.OpenReadAsync(cancellationToken: ct).ConfigureAwait(false);
                    return new ArtCraftWebAsset(stream, encoding);
                }
                catch (RequestFailedException ex) when (ex.Status == 404)
                {
                    // Try next encoding/path candidate.
                }
                catch (RequestFailedException ex)
                {
                    logger.LogDebug(ex, "Blob read failed for {BlobName}.", blob.Name);
                }
            }
        }

        return null;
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
