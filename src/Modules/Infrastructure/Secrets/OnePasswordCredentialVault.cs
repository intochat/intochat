using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Modules.Infrastructure.Secrets;

/// <summary>Configuration options for <see cref="OnePasswordCredentialVault"/> (1Password Connect Server).</summary>
public sealed class OnePasswordConnectOptions
{
    public const string SectionName = "IntoChatOS:Secrets:OnePassword";

    /// <summary>Base URI of the self-hosted 1Password Connect API (e.g. <c>http://localhost:8080</c>).</summary>
    public Uri? Host { get; set; }

    /// <summary>1Password Connect API bearer token (JWT).</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>Optional allowlist of 1Password vault names or IDs permitted for resolution. Empty permits all token-scoped vaults.</summary>
    public string[] AllowedVaults { get; set; } = [];

    public bool IsVaultAllowed(string vaultName, string? vaultId = null)
        => AllowedVaults is not { Length: > 0 }
            || AllowedVaults.Any(allowed =>
                string.Equals(allowed, vaultName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(vaultId) && string.Equals(allowed, vaultId, StringComparison.OrdinalIgnoreCase)));

    public void Validate()
    {
        if (Host is null || !Host.IsAbsoluteUri
            || (!string.Equals(Host.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(Host.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"{SectionName}:Host must be a valid HTTP or HTTPS URI.");
        }

        if (string.IsNullOrWhiteSpace(Token))
        {
            throw new InvalidOperationException($"{SectionName}:Token must be configured.");
        }
    }
}

/// <summary>
/// <see cref="ICredentialVault"/> backed by a self-hosted 1Password Connect Server REST API.
/// Resolves human-readable <c>op://vault/item/field</c> references on demand without duplicating secrets into OS state.
/// </summary>
internal sealed class OnePasswordCredentialVault : ICredentialVault
{
    public const string HttpClientName = "IntoChat.OnePassword.Connect";

    public CredentialVaultProvider Provider => CredentialVaultProvider.OnePasswordConnect;

    private readonly HttpClient _http;
    private readonly OnePasswordConnectOptions _options;

    public OnePasswordCredentialVault(HttpClient http, OnePasswordConnectOptions options)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _options.Validate();
    }

    public async ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken cancellationToken = default)
    {
        if (!reference.TryParseOnePassword(out var vaultName, out var itemTitle, out var fieldLabel))
        {
            throw new ArgumentException($"Unsupported secret reference '{reference}'. Expected 'op://vault/item/field'.", nameof(reference));
        }

        var vaultId = await FindVaultIdAsync(vaultName, cancellationToken).ConfigureAwait(false);
        if (vaultId is null)
        {
            return null;
        }

        var itemId = await FindItemIdAsync(vaultId, itemTitle, cancellationToken).ConfigureAwait(false);
        if (itemId is null)
        {
            return null;
        }

        var item = await SendGetAsync(
            $"/v1/vaults/{Uri.EscapeDataString(vaultId)}/items/{Uri.EscapeDataString(itemId)}",
            OnePasswordJsonContext.Default.OpItemDetail,
            cancellationToken).ConfigureAwait(false);

        return item?.Fields?.FirstOrDefault(f =>
            string.Equals(f.Label, fieldLabel, StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Id, fieldLabel, StringComparison.OrdinalIgnoreCase))?.Value;
    }

    public async ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default)
    {
        var vaults = await SendGetAsync("/v1/vaults", OnePasswordJsonContext.Default.ListOpVault, cancellationToken).ConfigureAwait(false);
        if (vaults is null || vaults.Count == 0)
        {
            return [];
        }

        var targetVaults = (string.IsNullOrWhiteSpace(vaultName)
                ? vaults
                : vaults.Where(v => string.Equals(v.Name, vaultName, StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(v.Id, vaultName, StringComparison.OrdinalIgnoreCase)))
            .Where(v => _options.IsVaultAllowed(v.Name, v.Id))
            .ToList();

        var results = new List<VaultItemSummary>();
        foreach (var vault in targetVaults)
        {
            var items = await SendGetAsync(
                $"/v1/vaults/{Uri.EscapeDataString(vault.Id)}/items",
                OnePasswordJsonContext.Default.ListOpItemHeader,
                cancellationToken).ConfigureAwait(false);

            if (items is null)
            {
                continue;
            }

            foreach (var item in items)
            {
                results.Add(new VaultItemSummary(item.Id, item.Title, vault.Name, item.Category ?? string.Empty));
            }
        }

        return results;
    }

    private async Task<string?> FindVaultIdAsync(string vaultNameOrId, CancellationToken cancellationToken)
    {
        var vaults = await SendGetAsync("/v1/vaults", OnePasswordJsonContext.Default.ListOpVault, cancellationToken).ConfigureAwait(false);
        var match = vaults?.FirstOrDefault(v =>
            string.Equals(v.Name, vaultNameOrId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(v.Id, vaultNameOrId, StringComparison.OrdinalIgnoreCase));
        return match is not null && _options.IsVaultAllowed(match.Name, match.Id) ? match.Id : null;
    }

    private async Task<string?> FindItemIdAsync(string vaultId, string itemTitleOrId, CancellationToken cancellationToken)
    {
        var items = await SendGetAsync(
            $"/v1/vaults/{Uri.EscapeDataString(vaultId)}/items",
            OnePasswordJsonContext.Default.ListOpItemHeader,
            cancellationToken).ConfigureAwait(false);

        return items?.FirstOrDefault(i =>
            string.Equals(i.Title, itemTitleOrId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(i.Id, itemTitleOrId, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private async Task<T?> SendGetAsync<T>(string relativePath, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> jsonTypeInfo, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_options.Host!, relativePath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.Token);

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(jsonTypeInfo, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Standard .NET <see cref="DelegatingHandler"/> that resolves a <see cref="SecretRef"/> via <see cref="ICredentialVault"/>
/// and injects a Bearer token at HTTP execution time so agents (e.g. Ino) never see raw credentials.
/// </summary>
internal sealed class SecretAuthDelegatingHandler(ICredentialVault vault, VaultSecretRef tokenReference, string scheme = "Bearer") : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = await vault.ResolveAsync(tokenReference, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException($"Credential reference '{tokenReference}' could not be resolved.");
        }

        request.Headers.Authorization = new AuthenticationHeaderValue(scheme, token);
        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed record OpVault(string Id, string Name);
internal sealed record OpItemHeader(string Id, string Title, string? Category);
internal sealed record OpItemDetail(string Id, string Title, List<OpField>? Fields);
internal sealed record OpField(string? Id, string? Label, string? Value);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(List<OpVault>))]
[JsonSerializable(typeof(List<OpItemHeader>))]
[JsonSerializable(typeof(OpItemDetail))]
internal sealed partial class OnePasswordJsonContext : JsonSerializerContext;
