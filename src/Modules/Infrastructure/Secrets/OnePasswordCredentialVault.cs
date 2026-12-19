using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Modules.Infrastructure.Secrets;

public sealed class OnePasswordConnectOptions
{
    public const string SectionName = "IntoChatOS:Secrets:OnePassword";

    public Uri? Host { get; set; }
    public string Token { get; set; } = string.Empty;
    public string[] AllowedVaults { get; set; } = [];

    public bool IsVaultAllowed(string vaultName, string? vaultId = null)
        => AllowedVaults is not { Length: > 0 }
            || AllowedVaults.Any(allowed =>
                string.Equals(allowed, vaultName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(vaultId) && string.Equals(allowed, vaultId, StringComparison.OrdinalIgnoreCase)));

    public void Validate()
    {
        BearerJsonVaultBase.ValidateHttpHost(Host, SectionName);
        if (string.IsNullOrWhiteSpace(Token))
        {
            throw new InvalidOperationException($"{SectionName}:Token must be configured.");
        }
    }
}

internal sealed class OnePasswordCredentialVault : BearerJsonVaultBase
{
    public const string HttpClientName = "IntoChat.OnePassword.Connect";

    private readonly OnePasswordConnectOptions _options;

    public OnePasswordCredentialVault(HttpClient http, OnePasswordConnectOptions options, TimeProvider? clock = null)
        : base(http, ValidateAndGetHost(options), options.Token, clock)
    {
        _options = options;
    }

    public override CredentialVaultProvider Provider => CredentialVaultProvider.OnePasswordConnect;

    public override async ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken cancellationToken = default)
    {
        if (!reference.TryParseOnePassword(out var vaultName, out var itemTitle, out var fieldLabel))
        {
            throw new ArgumentException($"Unsupported secret reference '{reference}'. Expected 'op://vault/item/field'.", nameof(reference));
        }

        var vaultId = await FindVaultIdAsync(vaultName, cancellationToken).ConfigureAwait(false);
        var itemId = vaultId is null ? null : await FindItemIdAsync(vaultId, itemTitle, cancellationToken).ConfigureAwait(false);
        if (vaultId is null || itemId is null)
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

    public override async ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default)
    {
        var vaults = await SendGetAsync("/v1/vaults", OnePasswordJsonContext.Default.ListOpVault, cancellationToken).ConfigureAwait(false);
        if (vaults is null || vaults.Count == 0)
        {
            return [];
        }

        var results = new List<VaultItemSummary>();
        foreach (var vault in FilterAllowedVaults(vaults, vaultName))
        {
            var items = await SendGetAsync($"/v1/vaults/{Uri.EscapeDataString(vault.Id)}/items", OnePasswordJsonContext.Default.ListOpItemHeader, cancellationToken).ConfigureAwait(false);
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

    private IEnumerable<OpVault> FilterAllowedVaults(List<OpVault> vaults, string? vaultName)
        => (string.IsNullOrWhiteSpace(vaultName)
                ? vaults
                : vaults.Where(v => string.Equals(v.Name, vaultName, StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(v.Id, vaultName, StringComparison.OrdinalIgnoreCase)))
            .Where(v => _options.IsVaultAllowed(v.Name, v.Id));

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
        var items = await SendGetAsync($"/v1/vaults/{Uri.EscapeDataString(vaultId)}/items", OnePasswordJsonContext.Default.ListOpItemHeader, cancellationToken).ConfigureAwait(false);
        return items?.FirstOrDefault(i =>
            string.Equals(i.Title, itemTitleOrId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(i.Id, itemTitleOrId, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private static Uri ValidateAndGetHost(OnePasswordConnectOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        return options.Host!;
    }
}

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
