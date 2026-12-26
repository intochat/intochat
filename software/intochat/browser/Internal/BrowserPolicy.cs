using System.Net;
using System.Net.Sockets;
using IntoChat.Sdk.Connectors.Http;

namespace IntoChat.Software.Browser.Internal;

internal static class PublicInternetGuard
{
    public static Uri EnsureAllowed(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
        {
            throw new HostNotAllowedException(rawUrl ?? "(empty)", null);
        }

        EnsureAllowed(uri);
        return uri;
    }

    public static void EnsureAllowed(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new HostNotAllowedException(uri.Host, uri.Scheme);
        }

        var host = uri.IdnHost.Trim('[', ']').TrimEnd('.');
        if (string.IsNullOrWhiteSpace(host)
            || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
        {
            throw new HostNotAllowedException(host, uri.Scheme);
        }

        if (IPAddress.TryParse(host, out var ip) && IsPrivateOrReserved(ip))
        {
            throw new HostNotAllowedException(host, uri.Scheme);
        }
    }

    private static bool IsPrivateOrReserved(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.Equals(IPAddress.IPv6None);
        }

        var b = address.GetAddressBytes();
        return b[0] == 10
            || b[0] == 127
            || b[0] == 0
            || (b[0] == 169 && b[1] == 254)
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168);
    }
}
