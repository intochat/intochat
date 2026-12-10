using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Modules.Infrastructure.Secrets;

/// <summary>Configuration options for <see cref="VaultwardenCredentialVault"/> (self-hosted Vaultwarden / Bitwarden API).</summary>
public sealed class VaultwardenOptions
{
    public const string SectionName = "IntoChatOS:Secrets:Vaultwarden";

    /// <summary>Base URI of the self-hosted Vaultwarden instance (e.g. <c>http://localhost:8085</c>).</summary>
    public Uri? Host { get; set; }

    /// <summary>Bearer access token for the Vaultwarden / Bitwarden API.</summary>
    public string ApiToken { get; set; } = string.Empty;

    public void Validate()
    {
        if (Host is null || !Host.IsAbsoluteUri
            || (!string.Equals(Host.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(Host.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"{SectionName}:Host must be a valid HTTP or HTTPS URI.");
        }

        if (string.IsNullOrWhiteSpace(ApiToken))
        {
            throw new InvalidOperationException($"{SectionName}:ApiToken must be configured.");
        }
    }
}

/// <summary>
/// <see cref="ICredentialVault"/> backed by a 100% self-hosted Vaultwarden (Bitwarden-compatible) server.
/// Resolves <c>bw://item/field</c> references (<c>username</c>, <c>password</c>, <c>notes</c>, or custom field names like <c>pat</c>).
/// </summary>
internal sealed class VaultwardenCredentialVault : ICredentialVault
{
    public const string HttpClientName = "IntoChat.Vaultwarden";

    public CredentialVaultProvider Provider => CredentialVaultProvider.Vaultwarden;

    private readonly HttpClient _http;
    private readonly VaultwardenOptions _options;
    private IReadOnlyList<VaultItemSummary>? _cachedSummaries;
    private Dictionary<string, string>? _idByTitle;
    private DateTimeOffset _indexExpiresAt;

    public VaultwardenCredentialVault(HttpClient http, VaultwardenOptions options)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _options.Validate();
    }

    public async ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken cancellationToken = default)
    {
        if (!reference.TryParseBitwarden(out var itemName, out var fieldName))
        {
            throw new ArgumentException($"Unsupported secret reference '{reference}'. Expected 'bw://item/field'.", nameof(reference));
        }

        // Fast path: if itemName is already a UUID or present in the lightweight header index, fetch ONLY that single cipher.
        string? targetId = Guid.TryParse(itemName, out _) ? itemName : null;
        if (targetId is null)
        {
            await EnsureIndexAsync(cancellationToken).ConfigureAwait(false);
            _idByTitle?.TryGetValue(itemName, out targetId);
        }

        BwCipher? cipher = null;
        if (!string.IsNullOrEmpty(targetId))
        {
            cipher = await SendGetAsync(
                $"/api/ciphers/{Uri.EscapeDataString(targetId)}",
                VaultwardenJsonContext.Default.BwCipher,
                cancellationToken).ConfigureAwait(false);
        }

        if (cipher is null)
        {
            var response = await SendGetAsync("/api/ciphers", VaultwardenJsonContext.Default.BwCipherListResponse, cancellationToken).ConfigureAwait(false);
            RebuildIndex(response?.Data);
            cipher = response?.Data?.FirstOrDefault(c =>
                string.Equals(c.Name, itemName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Id, itemName, StringComparison.OrdinalIgnoreCase));
        }

        if (cipher is null)
        {
            return null;
        }

        if (string.Equals(fieldName, "username", StringComparison.OrdinalIgnoreCase))
        {
            return cipher.Login?.Username;
        }

        if (string.Equals(fieldName, "password", StringComparison.OrdinalIgnoreCase))
        {
            return cipher.Login?.Password;
        }

        if (string.Equals(fieldName, "notes", StringComparison.OrdinalIgnoreCase))
        {
            return cipher.Notes;
        }

        return cipher.Fields?.FirstOrDefault(f =>
            string.Equals(f.Name, fieldName, StringComparison.OrdinalIgnoreCase))?.Value;
    }

    public async ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default)
    {
        await EnsureIndexAsync(cancellationToken).ConfigureAwait(false);
        return _cachedSummaries ?? [];
    }

    private async Task EnsureIndexAsync(CancellationToken cancellationToken)
    {
        if (_cachedSummaries is not null && DateTimeOffset.UtcNow < _indexExpiresAt)
        {
            return;
        }

        var response = await SendGetAsync("/api/ciphers", VaultwardenJsonContext.Default.BwCipherListResponse, cancellationToken).ConfigureAwait(false);
        RebuildIndex(response?.Data);
    }

    private void RebuildIndex(List<BwCipher>? ciphers)
    {
        if (ciphers is null || ciphers.Count == 0)
        {
            _cachedSummaries = [];
            _idByTitle = new(StringComparer.OrdinalIgnoreCase);
            _indexExpiresAt = DateTimeOffset.UtcNow.AddSeconds(30);
            return;
        }

        var summaries = new List<VaultItemSummary>(ciphers.Count);
        var idMap = new Dictionary<string, string>(ciphers.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var cipher in ciphers)
        {
            var category = cipher.Type switch
            {
                1 => "LOGIN",
                2 => "SECURE_NOTE",
                3 => "CARD",
                4 => "IDENTITY",
                _ => "ITEM",
            };
            summaries.Add(new VaultItemSummary(cipher.Id, cipher.Name, "Vaultwarden", category));
            idMap.TryAdd(cipher.Name, cipher.Id);
        }

        // Only retain non-secret metadata (IDs & titles) in memory — never cache plaintext logins or notes.
        _cachedSummaries = summaries;
        _idByTitle = idMap;
        _indexExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2);
    }

    private async Task<T?> SendGetAsync<T>(string relativePath, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> jsonTypeInfo, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_options.Host!, relativePath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiToken);

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(jsonTypeInfo, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed record BwCipherListResponse(List<BwCipher>? Data);
internal sealed record BwCipher(string Id, string Name, int Type, string? Notes, BwLogin? Login, List<BwField>? Fields);
internal sealed record BwLogin(string? Username, string? Password);
internal sealed record BwField(string? Name, string? Value);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(BwCipherListResponse))]
[JsonSerializable(typeof(BwCipher))]
internal sealed partial class VaultwardenJsonContext : JsonSerializerContext;
