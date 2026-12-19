using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Modules.Infrastructure.Secrets;

public sealed class VaultwardenOptions
{
    public const string SectionName = "IntoChatOS:Secrets:Vaultwarden";

    public Uri? Host { get; set; }
    public string ApiToken { get; set; } = string.Empty;

    public void Validate()
    {
        BearerJsonVaultBase.ValidateHttpHost(Host, SectionName);
        if (string.IsNullOrWhiteSpace(ApiToken))
        {
            throw new InvalidOperationException($"{SectionName}:ApiToken must be configured.");
        }
    }
}

internal sealed class VaultwardenCredentialVault : BearerJsonVaultBase
{
    public const string HttpClientName = "IntoChat.Vaultwarden";

    private readonly Lock _indexLock = new();
    private IReadOnlyList<VaultItemSummary>? _cachedSummaries;
    private Dictionary<string, string>? _idByTitle;
    private DateTimeOffset _indexExpiresAt;

    public VaultwardenCredentialVault(HttpClient http, VaultwardenOptions options, TimeProvider? clock = null)
        : base(http, ValidateAndGetHost(options), options.ApiToken, clock)
    {
    }

    public override CredentialVaultProvider Provider => CredentialVaultProvider.Vaultwarden;

    public override async ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken cancellationToken = default)
    {
        if (!reference.TryParseBitwarden(out var itemName, out var fieldName))
        {
            throw new ArgumentException($"Unsupported secret reference '{reference}'. Expected 'bw://item/field'.", nameof(reference));
        }

        var cipher = await FetchCipherByIdOrRefreshAsync(itemName, cancellationToken).ConfigureAwait(false);
        return cipher is null ? null : ExtractCipherField(cipher, fieldName);
    }

    public override async ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default)
    {
        await EnsureIndexAsync(cancellationToken).ConfigureAwait(false);
        lock (_indexLock)
        {
            return _cachedSummaries ?? [];
        }
    }

    private async Task<BwCipher?> FetchCipherByIdOrRefreshAsync(string itemName, CancellationToken cancellationToken)
    {
        string? targetId = Guid.TryParse(itemName, out _) ? itemName : null;
        if (targetId is null)
        {
            await EnsureIndexAsync(cancellationToken).ConfigureAwait(false);
            lock (_indexLock)
            {
                _ = _idByTitle?.TryGetValue(itemName, out targetId);
            }
        }

        if (!string.IsNullOrEmpty(targetId))
        {
            var found = await SendGetAsync($"/api/ciphers/{Uri.EscapeDataString(targetId)}", VaultwardenJsonContext.Default.BwCipher, cancellationToken).ConfigureAwait(false);
            if (found is not null)
            {
                return found;
            }
        }

        var response = await SendGetAsync("/api/ciphers", VaultwardenJsonContext.Default.BwCipherListResponse, cancellationToken).ConfigureAwait(false);
        RebuildIndex(response?.Data);
        return response?.Data?.FirstOrDefault(c =>
            string.Equals(c.Name, itemName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.Id, itemName, StringComparison.OrdinalIgnoreCase));
    }

    private static string? ExtractCipherField(BwCipher cipher, string fieldName)
    {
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

        return cipher.Fields?.FirstOrDefault(f => string.Equals(f.Name, fieldName, StringComparison.OrdinalIgnoreCase))?.Value;
    }

    private async Task EnsureIndexAsync(CancellationToken cancellationToken)
    {
        var now = Clock.GetUtcNow();
        lock (_indexLock)
        {
            if (_cachedSummaries is not null && now < _indexExpiresAt)
            {
                return;
            }
        }

        var response = await SendGetAsync("/api/ciphers", VaultwardenJsonContext.Default.BwCipherListResponse, cancellationToken).ConfigureAwait(false);
        RebuildIndex(response?.Data);
    }

    private void RebuildIndex(List<BwCipher>? ciphers)
    {
        var now = Clock.GetUtcNow();
        if (ciphers is null || ciphers.Count == 0)
        {
            lock (_indexLock)
            {
                _cachedSummaries = [];
                _idByTitle = new(StringComparer.OrdinalIgnoreCase);
                _indexExpiresAt = now.AddSeconds(30);
            }

            return;
        }

        var summaries = new List<VaultItemSummary>(ciphers.Count);
        var idMap = new Dictionary<string, string>(ciphers.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var cipher in ciphers)
        {
            summaries.Add(new VaultItemSummary(cipher.Id, cipher.Name, "Vaultwarden", MapCategory(cipher.Type)));
            _ = idMap.TryAdd(cipher.Name, cipher.Id);
        }

        lock (_indexLock)
        {
            _cachedSummaries = summaries;
            _idByTitle = idMap;
            _indexExpiresAt = now.AddMinutes(2);
        }
    }

    private static string MapCategory(int type) => type switch
    {
        1 => "LOGIN",
        2 => "SECURE_NOTE",
        3 => "CARD",
        4 => "IDENTITY",
        _ => "ITEM",
    };

    private static Uri ValidateAndGetHost(VaultwardenOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        return options.Host!;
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
