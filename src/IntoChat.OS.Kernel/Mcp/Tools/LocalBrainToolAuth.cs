using System.Net;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Edge;
using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Kernel.Mcp.Tools;

internal static class LocalBrainToolAuth
{
    internal static BrainId AuthorizeBrain(
        McpCaller caller,
        IHttpContextAccessor? httpContextAccessor,
        string tool)
    {
        var stamped = caller.Stamp(tool);
        if (GuestSurface.Is(stamped)
            || stamped.For is null
            || stamped.RemoteVerified
            || !BrainScope.IsValidId(stamped.Brain.Value))
        {
            throw new UnauthorizedAccessException($"'{tool}' requires an authenticated owner-scoped non-guest brain caller.");
        }

        var isOwnerStanding = stamped.Standing == Standing.Owner;
        var isLocalPresenceCaller = !isOwnerStanding
            && string.Equals(stamped.For.Principal, AccountSession.DefaultLogin, StringComparison.Ordinal)
            && IsValidLocalPresenceSession(httpContextAccessor?.HttpContext);
        if (!isOwnerStanding && !isLocalPresenceCaller)
        {
            throw new UnauthorizedAccessException($"'{tool}' requires an authenticated owner-scoped non-guest brain caller.");
        }

        return stamped.Brain;
    }

    internal static bool IsValidLocalPresenceSession(HttpContext? http)
    {
        if (http is null)
        {
            return false;
        }

        if (EdgeSession.Current(http) is not { Proof: var proof }
            || (!string.Equals(proof, CallerProofKinds.Presence, StringComparison.Ordinal)
                && !string.Equals(proof, CallerProofKinds.Loopback, StringComparison.Ordinal))) { return false; }

        if (http.Request.Headers.ContainsKey("Forwarded")
            || http.Request.Headers.ContainsKey("CF-Connecting-IP")
            || http.Request.Headers.ContainsKey("X-Forwarded-For")
            || http.Request.Headers.ContainsKey("X-Real-IP"))
        {
            return false;
        }

        if (http.Connection.RemoteIpAddress is not { } ip)
        {
            return false;
        }

        return IPAddress.IsLoopback(ip) || (ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip.MapToIPv4()));
    }
}
