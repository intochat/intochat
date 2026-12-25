using System.Net.Http.Headers;
using IntoChat.Provisioning.Mcp;

namespace IntoChat.Provisioning.Http;

/// <summary>
/// Ring-0 TLS-edge secret custody bridge. Strips secret slot headers and resolves
/// <c>X-IntoChat-Secret-Slot</c>, <c>secret://</c>, and <c>vault:</c> references
/// only after enforcing HTTPS and an explicit non-empty SNI host allowlist.
/// </summary>
public sealed class SlotProxyAuthBridge
{
    public const string SecretSlotHeader = "X-IntoChat-Secret-Slot";
    public const string SecretSchemePrefix = "secret://";
    public const string VaultPrefix = "vault:";
    private const string BearerPrefix = "Bearer ";

    private readonly McpVaultSecretResolver _vaultResolver;
    private readonly string[] _allowedEgressSniHosts;
    private readonly bool _allowLoopbackHttp;

    public SlotProxyAuthBridge(McpVaultSecretResolver vaultResolver, IReadOnlyList<string> allowedEgressSniHosts)
    {
        ArgumentNullException.ThrowIfNull(vaultResolver);
        ArgumentNullException.ThrowIfNull(allowedEgressSniHosts);

        var normalized = allowedEgressSniHosts
            .Where(static host => !string.IsNullOrWhiteSpace(host))
            .Select(static host => host.Trim())
            .ToArray();

        if (normalized.Length == 0)
        {
            throw new ArgumentException("At least one allowed egress SNI host must be configured.", nameof(allowedEgressSniHosts));
        }

        _vaultResolver = vaultResolver;
        _allowedEgressSniHosts = normalized;
    }

    internal SlotProxyAuthBridge(
        McpVaultSecretResolver vaultResolver,
        IReadOnlyList<string>? allowedEgressSniHosts,
        bool allowAnyHttpsWhenNoHostList,
        bool allowLoopbackHttp = false)
    {
        ArgumentNullException.ThrowIfNull(vaultResolver);
        var normalized = (allowedEgressSniHosts ?? [])
            .Where(static host => !string.IsNullOrWhiteSpace(host))
            .Select(static host => host.Trim())
            .ToArray();
        if (normalized.Length == 0 && !allowAnyHttpsWhenNoHostList)
        {
            throw new ArgumentException("At least one allowed egress SNI host must be configured.", nameof(allowedEgressSniHosts));
        }

        _vaultResolver = vaultResolver;
        _allowedEgressSniHosts = normalized;
        _allowLoopbackHttp = allowLoopbackHttp;
    }

    public IReadOnlyList<string> AllowedEgressSniHosts => _allowedEgressSniHosts;

    public async ValueTask ApplyAsync(HttpRequestMessage request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var uri = request.RequestUri
            ?? throw new InvalidOperationException("HTTP request URI must be set before applying Ring-0 slot proxy authentication.");

        _ = McpTransportSecurity.ValidateHttpEndpoint(
            uri.AbsoluteUri,
            _allowedEgressSniHosts.Length > 0 ? _allowedEgressSniHosts : null,
            allowLoopbackHttp: _allowLoopbackHttp);

        if (request.Headers.TryGetValues(SecretSlotHeader, out var slotValues))
        {
            var slotRef = slotValues.FirstOrDefault(static v => !string.IsNullOrWhiteSpace(v))?.Trim();
            _ = request.Headers.Remove(SecretSlotHeader);

            if (!string.IsNullOrWhiteSpace(slotRef))
            {
                var key = ExtractSecretKey(slotRef) ?? slotRef;
                var secret = await ResolveRequiredSecretAsync(key, ct).ConfigureAwait(false);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            }
        }

        var headerNames = request.Headers.Select(static h => h.Key).ToArray();
        foreach (var name in headerNames)
        {
            if (!request.Headers.TryGetValues(name, out var values))
            {
                continue;
            }

            var materialized = values.ToArray();
            var changed = false;
            for (var i = 0; i < materialized.Length; i++)
            {
                var resolved = await TryResolveHeaderValueAsync(materialized[i], ct).ConfigureAwait(false);
                if (resolved is not null)
                {
                    materialized[i] = resolved;
                    changed = true;
                }
            }

            if (changed)
            {
                _ = request.Headers.Remove(name);
                _ = request.Headers.TryAddWithoutValidation(name, materialized);
            }
        }
    }

    private async ValueTask<string?> TryResolveHeaderValueAsync(string value, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        var hasBearer = trimmed.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase);
        var candidate = hasBearer ? trimmed[BearerPrefix.Length..].Trim() : trimmed;
        var key = ExtractSecretKey(candidate);
        if (key is null)
        {
            return null;
        }

        var secret = await ResolveRequiredSecretAsync(key, ct).ConfigureAwait(false);
        return hasBearer ? $"{BearerPrefix}{secret}" : secret;
    }

    private static string? ExtractSecretKey(string candidate)
    {
        if (candidate.StartsWith(SecretSchemePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var key = candidate[SecretSchemePrefix.Length..].Trim();
            if (string.IsNullOrEmpty(key))
            {
                throw new ArgumentException("Secret URI reference must specify a non-empty key.");
            }

            return key;
        }

        if (candidate.StartsWith(VaultPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var key = candidate[VaultPrefix.Length..].Trim();
            if (string.IsNullOrEmpty(key))
            {
                throw new ArgumentException("Vault secret reference must specify a non-empty key.");
            }

            return key;
        }

        return null;
    }

    private async ValueTask<string> ResolveRequiredSecretAsync(string secretKey, CancellationToken ct)
    {
        var secret = await _vaultResolver(secretKey, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new IntoChat.Capabilities.Secrets.SecretNotConfiguredException(secretKey);
        }

        return secret;
    }
}

public sealed class SlotProxyDelegatingHandler : DelegatingHandler
{
    private readonly SlotProxyAuthBridge _bridge;

    public SlotProxyDelegatingHandler(SlotProxyAuthBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        _bridge = bridge;
    }

    public SlotProxyDelegatingHandler(SlotProxyAuthBridge bridge, HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        _bridge = bridge;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await _bridge.ApplyAsync(request, cancellationToken).ConfigureAwait(false);
        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
