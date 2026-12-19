namespace IntoChat.OS.Modules.AI.Models.AzureFoundry;

internal static class AzureFoundryEndpoint
{
    internal const string ModelIdPrefix = "foundry/";

    private static readonly string[] TrustedEntraHostSuffixes =
    [
        ".services.ai.azure.com",
        ".openai.azure.com",
        ".cognitiveservices.azure.com",
    ];

    internal static string DeploymentNameOf(string modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        var trimmed = modelId.Trim();
        return trimmed.StartsWith(ModelIdPrefix, StringComparison.OrdinalIgnoreCase)
            ? trimmed[ModelIdPrefix.Length..]
            : trimmed;
    }

    internal static bool TryNormalize(string? raw, out Uri normalized)
    {
        normalized = null!;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        try
        {
            normalized = Normalize(raw);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    internal static Uri Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new ArgumentException("Azure AI Foundry endpoint is required.", nameof(raw));
        }

        var trimmed = raw.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException("Azure AI Foundry endpoint must be an absolute URL without credentials, query strings, or fragments.", nameof(raw));
        }

        var isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var isLoopbackHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && uri.IsLoopback;
        if (!isHttps && !isLoopbackHttp)
        {
            throw new ArgumentException("Azure AI Foundry endpoint must use https:// (http:// is allowed only for loopback).", nameof(raw));
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length == 0) { path = "/openai/v1"; }
        else if (path.EndsWith("/openai", StringComparison.OrdinalIgnoreCase)) { path += "/v1"; }

        return new UriBuilder(uri) { Path = path, Query = string.Empty, Fragment = string.Empty }.Uri;
    }

    internal static bool IsTrustedEntraHost(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (endpoint.IsLoopback)
        {
            return true;
        }

        var host = endpoint.IdnHost;
        foreach (var suffix in TrustedEntraHostSuffixes)
        {
            if (host.Length > suffix.Length && host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static Uri RealtimeOf(Uri openAiV1Endpoint)
    {
        ArgumentNullException.ThrowIfNull(openAiV1Endpoint);
        var scheme = string.Equals(openAiV1Endpoint.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ? "ws" : "wss";
        var path = openAiV1Endpoint.AbsolutePath.TrimEnd('/');
        if (!path.EndsWith("/realtime", StringComparison.OrdinalIgnoreCase))
        {
            path += "/realtime";
        }

        return new UriBuilder(openAiV1Endpoint) { Scheme = scheme, Path = path, Query = string.Empty, Fragment = string.Empty }.Uri;
    }
}
