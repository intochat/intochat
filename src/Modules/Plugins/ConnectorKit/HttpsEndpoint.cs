namespace IntoChat.OS.Modules.Plugins.ConnectorKit;

// The one URL rule for connector endpoints a person or deployment configures. It wraps the shared framework check
// (HttpHosts.IsAllowedEndpoint) so every plugin refuses the same forbidden targets instead of restating its own rule.
internal static class HttpsEndpoint
{
    // Absolute http(s) URL with a host and no credentials; an IP literal must be public or loopback. With requireHttps,
    // http passes only for a loopback host; without it, http is allowed anywhere (SearXNG's own search server).
    public static bool IsValid(Uri? url, bool requireHttps, bool allowLoopbackHttp = false)
    {
        if (url is null || !url.IsAbsoluteUri)
        {
            return false;
        }

        if (!DigitalBrain.Capabilities.Http.HttpHosts.IsAllowedEndpoint(url, requireHttps: false))
        {
            return false;
        }

        if (url.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        return url.Scheme == Uri.UriSchemeHttp && (!requireHttps || (allowLoopbackHttp && url.IsLoopback));
    }

    // True when the URL is an absolute http(s) URL without credentials, query or fragment, and with a clean host.
    // Directory endpoints additionally end in '/'. HTTPS is required unless loopback http is allowed.
    public static bool IsCleanBase(Uri? url, bool requireHttps = true, bool allowLoopbackHttp = true, bool directory = true)
    {
        if (!IsValid(url, requireHttps: requireHttps, allowLoopbackHttp: allowLoopbackHttp))
        {
            return false;
        }

        return url!.UserInfo.Length == 0
            && url.Query.Length == 0
            && url.Fragment.Length == 0
            && (!directory || url.AbsolutePath.EndsWith('/'));
    }

    // Parses a configured base URL (a deployment container address) as absolute http(s).
    public static bool TryParseHttp(string? value, out Uri uri)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && Uri.TryCreate(value.Trim(), UriKind.Absolute, out var parsed)
            && parsed.Scheme is "http" or "https")
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }
}
