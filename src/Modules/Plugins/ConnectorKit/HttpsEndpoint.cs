namespace IntoChat.OS.Modules.Plugins.ConnectorKit;

internal static class HttpsEndpoint
{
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
