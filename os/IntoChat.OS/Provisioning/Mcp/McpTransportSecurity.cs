namespace IntoChat.Provisioning.Mcp;

public delegate ValueTask<string?> McpVaultSecretResolver(string secretKey, CancellationToken ct = default);

internal static class McpTransportSecurity
{
    private const string VaultPrefix = "vault:";
    private const string BearerPrefix = "Bearer ";

    public static Uri ValidateHttpEndpoint(
        string url,
        IReadOnlyList<string>? allowedEgressSniHosts = null,
        bool allowLoopbackHttp = false)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException("An MCP HTTP endpoint must be an absolute http(s) URL without credentials.", nameof(url));
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !(allowLoopbackHttp && uri.IsLoopback))
        {
            throw new InvalidOperationException($"MCP HTTP endpoint '{uri}' must use HTTPS.");
        }

        if (allowedEgressSniHosts is { Count: > 0 } && !IsHostAllowed(uri.Host, allowedEgressSniHosts))
        {
            throw new InvalidOperationException(
                $"MCP endpoint host '{uri.Host}' is not permitted by SoftwareDescriptor.AllowedEgressSniHosts.");
        }

        return uri;
    }

    public static async ValueTask<Dictionary<string, string>?> ResolveAuthHeadersAsync(
        IReadOnlyDictionary<string, string>? authHeaders,
        McpVaultSecretResolver? vaultResolver,
        CancellationToken ct = default)
    {
        if (authHeaders is null || authHeaders.Count == 0)
        {
            return null;
        }

        var resolved = new Dictionary<string, string>(authHeaders.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in authHeaders)
        {
            resolved[name] = await ResolveHeaderValueAsync(value, vaultResolver, ct).ConfigureAwait(false);
        }

        return resolved;
    }

    private static async ValueTask<string> ResolveHeaderValueAsync(
        string value,
        McpVaultSecretResolver? vaultResolver,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        var trimmed = value.Trim();
        var hasBearer = trimmed.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase);
        var candidate = hasBearer ? trimmed[BearerPrefix.Length..].Trim() : trimmed;
        if (!candidate.StartsWith(VaultPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        var secretKey = candidate[VaultPrefix.Length..].Trim();
        if (string.IsNullOrEmpty(secretKey))
        {
            throw new ArgumentException("Vault secret reference must specify a non-empty key.");
        }

        if (vaultResolver is null)
        {
            throw new InvalidOperationException($"Vault secret resolver is not configured to resolve '{secretKey}'.");
        }

        var secret = await vaultResolver(secretKey, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException($"Vault secret '{secretKey}' was not found.");
        }

        return hasBearer ? $"{BearerPrefix}{secret}" : secret;
    }

    private static bool IsHostAllowed(string host, IReadOnlyList<string> allowedHosts)
    {
        foreach (var pattern in allowedHosts)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                continue;
            }

            var trimmed = pattern.Trim();
            if (trimmed.StartsWith("*.", StringComparison.Ordinal))
            {
                var suffix = trimmed[1..];
                if (host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && host.Length > suffix.Length)
                {
                    return true;
                }
            }
            else if (string.Equals(host, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
