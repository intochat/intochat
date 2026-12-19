using System.Net;
using DigitalBrain.Capabilities.Http;

namespace IntoChat.OS.Kernel.Sandbox;

internal static class SandboxCallbackUrlPolicy
{
    public static bool TryValidateAndNormalize(
        string? rawUrl, bool allowLoopback, out string canonicalOrigin, out string? rejectionReason)
    {
        canonicalOrigin = string.Empty;
        if (!TryParseAllowedUri(rawUrl, out var uri, out rejectionReason))
        {
            return false;
        }

        var cleanHost = uri!.IdnHost.Trim('[', ']').TrimEnd('.');
        if (IsLoopbackHost(cleanHost))
        {
            return ValidateLoopback(uri, cleanHost, allowLoopback, out canonicalOrigin, out rejectionReason);
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            rejectionReason = $"Non-loopback KernelCallbackUrl must use https:// (rejected '{uri.Scheme}').";
            return false;
        }

        if (HttpHosts.IsPrivateOrLoopback(cleanHost))
        {
            rejectionReason = $"KernelCallbackUrl host '{cleanHost}' is in a private, link-local, metadata, or reserved network range.";
            return false;
        }

        canonicalOrigin = $"{Uri.UriSchemeHttps}://{uri.Authority}";
        return true;
    }

    private static bool TryParseAllowedUri(string? rawUrl, out Uri? uri, out string? rejectionReason)
    {
        uri = null;
        rejectionReason = null;
        if (string.IsNullOrWhiteSpace(rawUrl)) { rejectionReason = "KernelCallbackUrl is empty."; return false; }
        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out uri)) { rejectionReason = "KernelCallbackUrl must be a valid absolute URI."; return false; }
        if (!string.IsNullOrEmpty(uri.UserInfo)) { rejectionReason = "KernelCallbackUrl must not contain embedded userinfo credentials."; return false; }
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            rejectionReason = $"KernelCallbackUrl scheme '{uri.Scheme}' is not allowed.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.IdnHost)) { rejectionReason = "KernelCallbackUrl must specify a host."; return false; }
        return true;
    }

    private static bool ValidateLoopback(Uri uri, string cleanHost, bool allowLoopback, out string canonicalOrigin, out string? rejectionReason)
    {
        if (!allowLoopback)
        {
            canonicalOrigin = string.Empty;
            rejectionReason = $"Loopback KernelCallbackUrl host '{cleanHost}' is blocked unless SandboxOptions.AllowLoopbackKernelCallback is enabled.";
            return false;
        }

        canonicalOrigin = $"{uri.Scheme.ToLowerInvariant()}://{uri.Authority}";
        rejectionReason = null;
        return true;
    }

    public static EgressPolicy Reach(bool allowLoopback) => allowLoopback ? EgressPolicy.LoopbackAllowed : EgressPolicy.Public;

    private static bool IsLoopbackHost(string cleanHost)
        => string.Equals(cleanHost, "localhost", StringComparison.OrdinalIgnoreCase)
            || cleanHost.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(cleanHost, out var ip) && IsLoopbackAddress(ip));

    private static bool IsLoopbackAddress(IPAddress address)
        => IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
}
