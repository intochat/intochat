using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Sandbox.Marketplace;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal sealed record RemoteBundleFetchResult(byte[]? Payload, string? Error)
{
    public bool Succeeded => Payload is not null && string.IsNullOrEmpty(Error);

    public static RemoteBundleFetchResult Ok(byte[] payload) => new(payload, null);

    public static RemoteBundleFetchResult Fail(string error) => new(null, error);
}

internal interface IRemoteSkillBundleFetcher
{
    Task<RemoteBundleFetchResult> FetchAsync(Uri uri, CancellationToken ct = default);
}

internal sealed class HttpRemoteSkillBundleFetcher : IRemoteSkillBundleFetcher
{
    public const string EgressClientName = "marketplace.remote-bundle";
    public const int DefaultMaxRedirects = 3;
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(15);

    private readonly IEgress _egress;
    private readonly TimeSpan _requestTimeout;
    private readonly int _maxRedirects;

    [ActivatorUtilitiesConstructor]
    public HttpRemoteSkillBundleFetcher(IEgress? egress = null)
        : this(egress ?? Egress.PublicOnly, DefaultRequestTimeout, DefaultMaxRedirects)
    { }

    internal HttpRemoteSkillBundleFetcher(IEgress egress, TimeSpan requestTimeout, int maxRedirects = DefaultMaxRedirects)
    {
        ArgumentNullException.ThrowIfNull(egress);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(requestTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(maxRedirects);
        _egress = egress;
        _requestTimeout = requestTimeout;
        _maxRedirects = maxRedirects;
    }

    internal static string? ValidateRemoteUri(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return "Only signed https:// or intochat:// package URLs are allowed.";
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return "Only signed https:// or intochat:// package URLs are allowed.";
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return "Package URLs cannot include embedded credentials.";
        }

        var host = uri.IdnHost;
        if (string.IsNullOrWhiteSpace(host))
        {
            return "Package URL must specify a valid host.";
        }

        if (HttpHosts.IsPrivateOrLoopback(host))
        {
            return "Remote package URLs cannot target private or local network addresses.";
        }

        return null;
    }

    public async Task<RemoteBundleFetchResult> FetchAsync(Uri uri, CancellationToken ct = default)
    {
        if (ValidateRemoteUri(uri) is { } validationError)
        {
            return RemoteBundleFetchResult.Fail(validationError);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_requestTimeout);

        try
        {
            var client = _egress.Client(EgressClientName);
            return await Egress.Follow(
                client,
                uri,
                hopAllowed: static hop => ValidateRemoteUri(hop) is null,
                maxRedirects: _maxRedirects,
                read: async (_, response) =>
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        return RemoteBundleFetchResult.Fail(
                            $"Could not download package (HTTP {(int)response.StatusCode}). Check the URL and try again.");
                    }

                    if (response.Content.Headers.ContentLength is { } contentLength
                        && contentLength > SoftwareSkillPackage.MaxBundleBytes)
                    {
                        return RemoteBundleFetchResult.Fail(
                            $"Package exceeds the maximum allowed size of {SoftwareSkillPackage.MaxBundleBytes / (1024 * 1024)} MB.");
                    }

                    await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
                    var payload = await SkillBundleHttpValidator
                        .ReadBoundedBodyAsync(stream, SoftwareSkillPackage.MaxBundleBytes, timeoutCts.Token)
                        .ConfigureAwait(false);
                    if (payload is null)
                    {
                        return RemoteBundleFetchResult.Fail(
                            $"Package exceeds the maximum allowed size of {SoftwareSkillPackage.MaxBundleBytes / (1024 * 1024)} MB.");
                    }

                    if (payload.Length == 0)
                    {
                        return RemoteBundleFetchResult.Fail("Downloaded package is empty.");
                    }

                    return RemoteBundleFetchResult.Ok(payload);
                },
                timeoutCts.Token).ConfigureAwait(false);
        }
        catch (HostNotAllowedException)
        {
            return RemoteBundleFetchResult.Fail(
                "Remote package URL or redirect targets a blocked, non-HTTPS, or private network host.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return RemoteBundleFetchResult.Fail("Package download timed out. Please try again.");
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            return RemoteBundleFetchResult.Fail($"Package URL exceeded the maximum redirect limit ({_maxRedirects}).");
        }
        catch (HttpRequestException ex)
        {
            return RemoteBundleFetchResult.Fail($"Could not download package: {ex.Message}");
        }
    }
}
