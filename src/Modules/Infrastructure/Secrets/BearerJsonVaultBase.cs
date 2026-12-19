using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Modules.Infrastructure.Secrets;

internal abstract class BearerJsonVaultBase : ICredentialVault
{
    private readonly HttpClient _http;
    private readonly Uri _baseUri;
    private readonly string _bearerToken;

    protected TimeProvider Clock { get; }

    public abstract CredentialVaultProvider Provider { get; }

    protected BearerJsonVaultBase(
        HttpClient http,
        Uri baseUri,
        string bearerToken,
        TimeProvider? clock)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _baseUri = baseUri ?? throw new ArgumentNullException(nameof(baseUri));
        if (string.Equals(_baseUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && !_baseUri.IsLoopback)
        {
            throw new InvalidOperationException("Vault base URI must use HTTPS for non-loopback endpoints.");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);
        _bearerToken = bearerToken;
        Clock = clock ?? TimeProvider.System;
    }

    public abstract ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken cancellationToken = default);

    public abstract ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default);

    internal static void ValidateHttpHost(Uri? host, string sectionName)
    {
        if (host is null || !host.IsAbsoluteUri
            || (!string.Equals(host.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(host.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"{sectionName}:Host must be a valid HTTP or HTTPS URI.");
        }

        if (string.Equals(host.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && !host.IsLoopback)
        {
            throw new InvalidOperationException($"{sectionName}:Host must use HTTPS for non-loopback endpoints.");
        }
    }

    protected async Task<T?> SendGetAsync<T>(
        string relativePath,
        JsonTypeInfo<T> jsonTypeInfo,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_baseUri, relativePath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _bearerToken);

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }

        _ = response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(jsonTypeInfo, cancellationToken).ConfigureAwait(false);
    }
}
