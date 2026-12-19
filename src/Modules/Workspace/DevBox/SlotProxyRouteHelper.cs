using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Yarp.ReverseProxy.Forwarder;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal static class SlotProxyRouteHelper
{
    private static readonly HashSet<string> StrippedClientAuthHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization", "Cookie", "X-Api-Key", "Proxy-Authorization", "X-Auth-Token", SlotProxyAuthBridge.SlotTokenHeader, "X-IntoChat-Target-Host",
    };

    public static bool TryResolveTargetRoute(
        HttpRequest request, ConcurrentDictionary<string, SlotProxyApiRoute> routes, out SlotProxyApiRoute route, out string relativePath)
    {
        route = null!;
        relativePath = "/";
        var rawPath = request.Path.Value ?? "/";
        if (request.Headers.TryGetValue("X-IntoChat-Target-Host", out var headerHost) && !string.IsNullOrWhiteSpace(headerHost.ToString()))
        {
            if (routes.TryGetValue(headerHost.ToString().Trim().ToLowerInvariant(), out route!)) { relativePath = rawPath; return true; }
        }
        const string prefix = "/proxy/";
        if (rawPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var remainder = rawPath[prefix.Length..];
            var slash = remainder.IndexOf('/');
            var hostSegment = (slash >= 0 ? remainder[..slash] : remainder).Trim().ToLowerInvariant();
            if (routes.TryGetValue(hostSegment, out route!)) { relativePath = slash >= 0 ? remainder[slash..] : "/"; return true; }
        }
        return false;
    }

    public sealed class SlotSecretTransformer(SlotProxyApiRoute route, string secret, string relativePath) : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(
            HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken cancellationToken)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken).ConfigureAwait(false);
            foreach (var h in StrippedClientAuthHeaders) { proxyRequest.Headers.Remove(h); }
            proxyRequest.Headers.Host = null;
            proxyRequest.Headers.TryAddWithoutValidation(route.HeaderName, route.HeaderValuePrefix + secret);
            proxyRequest.RequestUri = RequestUtilities.MakeDestinationAddress(
                destinationPrefix, new PathString(relativePath.StartsWith('/') ? relativePath : "/" + relativePath), httpContext.Request.QueryString);
        }
    }
}
