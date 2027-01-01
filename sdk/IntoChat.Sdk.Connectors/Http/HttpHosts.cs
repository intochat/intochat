using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace IntoChat.Sdk.Connectors.Http;

public static class HttpHosts
{
    private static readonly IdnMapping Idn = new();

    public static void RequirePublic(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var host = url.IsAbsoluteUri ? url.IdnHost : string.Empty;
        var web = url.IsAbsoluteUri && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);
        if (!web || host.Length == 0)
        {
            throw new HostNotAllowedException(host.Length == 0 ? "(no host)" : host, url.IsAbsoluteUri ? url.Scheme : null);
        }

        if (IsPrivateOrLoopback(host))
        {
            throw new HostNotAllowedException(host, url.IsAbsoluteUri ? url.Scheme : null);
        }
    }

    public static void Require(Uri url, IReadOnlyList<string> allowed)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(allowed);
        RequirePublic(url);

        if (!Covers(allowed, url.IdnHost))
        {
            throw new HostNotAllowedException(url.IdnHost, url.Scheme);
        }
    }

    public static bool IsPrivateOrLoopback(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return true;
        }

        var clean = host.Trim('[', ']').TrimEnd('.');
        if (string.Equals(clean, "localhost", StringComparison.OrdinalIgnoreCase)
            || clean.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || clean.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (IPAddress.TryParse(clean, out var ip))
        {
            return !IsPublic(ip);
        }

        return false;
    }

    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] is not (0 or 10 or 127) && b[0] < 224
                && !(b[0] == 100 && (b[1] & 0xC0) == 64)
                && !(b[0] == 169 && b[1] == 254)
                && !(b[0] == 172 && b[1] is >= 16 and <= 31)
                && !(b[0] == 192 && (b[1] == 168 || (b[1] == 0 && b[2] is 0 or 2) || (b[1] == 88 && b[2] == 99)))
                && !(b[0] == 198 && (b[1] is 18 or 19 || (b[1] == 51 && b[2] == 100)))
                && !(b[0] == 203 && b[1] == 0 && b[2] == 113);
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6 && (b[0] & 0xE0) == 0x20
            && !(b[0] == 0x20 && b[1] == 0x02)
            && !(b[0] == 0x20 && b[1] == 0x01 && (b[2] < 2 || (b[2] == 0x0D && b[3] == 0xB8)))
            && !(b[0] == 0x3F && b[1] == 0xFF && (b[2] & 0xF0) == 0);
    }

    public static bool IsPublicOrLoopback(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return IPAddress.IsLoopback(address) || IsPublic(address);
    }

    public static bool IsPublicOrPrivate(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || IsPublic(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 100 && (b[1] & 0xC0) == 64); // Tailscale / RFC6598 CGNAT
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            return (b[0] & 0xFE) == 0xFC; // ULA fc00::/7 (e.g. Tailscale fd7a:115c:a1e0::/48); link-local fe80::/10 remains blocked
        }

        return false;
    }

    public static bool IsAllowedEndpoint(Uri url, bool requireHttps)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri
            || url.Scheme is not ("http" or "https")
            || !string.IsNullOrEmpty(url.UserInfo)
            || string.IsNullOrWhiteSpace(url.Host))
        {
            return false;
        }

        if (IPAddress.TryParse(url.DnsSafeHost, out var ip) && !IsPublicOrLoopback(ip))
        {
            return false;
        }

        return !requireHttps || url.Scheme == Uri.UriSchemeHttps || url.IsLoopback;
    }

    public static bool Covers(IReadOnlyList<string> allowed, string host)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        ArgumentNullException.ThrowIfNull(host);
        return Ascii(host) is { } name && allowed.Any(entry => Matches(entry, name));
    }

    private static bool Matches(string? entry, string host)
    {
        if (entry is null)
        {
            return false;
        }

        var wildcard = entry.StartsWith("*.", StringComparison.Ordinal);
        if (Ascii(wildcard ? entry[2..] : entry) is not { } name)
        {
            return false;
        }

        if (wildcard)
        {
            return name.Contains('.', StringComparison.Ordinal)
                && host.Length > name.Length + 1
                && host.EndsWith("." + name, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(name, host, StringComparison.OrdinalIgnoreCase);
    }

    private static string? Ascii(string name)
    {
        if (name.Length == 0 || name.Contains('*', StringComparison.Ordinal) || name.Split('.').Any(label => label.Length == 0))
        {
            return null;
        }

        try
        {
            return Idn.GetAscii(name);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
