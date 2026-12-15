using System.Net;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Edge.Proofs;

/// <summary>
/// The single local-development bypass: the caller is this machine's owner when the run mode opted in
/// (<see cref="EdgeOptions.TrustLoopbackAgents"/>), the posture is Open, the topology is local and the peer is loopback.
/// A request a proxy relayed is not this machine's owner, and a brain-scoped route acts in that brain —
/// the same scope a cookie session gets. Every other deployment composes this proof too; it never answers there.
/// </summary>
internal sealed class LoopbackAgentProof(
    IOptions<AuthOptions> auth,
    IOptions<EdgeOptions> edgeOptions,
    IConfiguration configuration,
    EdgeAuthority edge) : ICallerProof
{
    public string Kind => CallerProofKinds.Loopback;

    public Caller? Prove(HttpContext http)
    {
        if (!edgeOptions.Value.TrustLoopbackAgents
            || auth.Value.Posture != IdentityPosture.Open
            || !BindPolicy.IsLocal(configuration)
            || http.Connection.RemoteIpAddress is not { } ip
            || !IsLoopback(ip)
            || !IsLocalPeerOrLocalGateway(http.Request.Headers))
        {
            return null;
        }

        var login = AccountSession.DefaultLogin;
        var brain = RouteBrain(http) ?? AccountSession.DefaultBrain(login, null);
        return edge.Person(login, login, new BrainId(brain));
    }

    // Direct loopback requests have no forwarding headers. In local Aspire run mode, the YARP front container
    // (bound exclusively to 127.0.0.1:5080) forwards requests from the host machine with X-Forwarded-Host: localhost:<port>
    // and X-Forwarded-For equal to loopback or the local Docker bridge gateway (e.g. 172.18.0.1 / 192.168.65.1).
    // Any public tunnel (Cloudflare, ngrok, devtunnel) carries an external X-Forwarded-Host or public X-Forwarded-For and is refused.
    private static bool IsLocalPeerOrLocalGateway(IHeaderDictionary headers)
    {
        if (headers.ContainsKey("Forwarded") || headers.ContainsKey("CF-Connecting-IP"))
        {
            return false;
        }

        var hasXff = headers.TryGetValue("X-Forwarded-For", out var xffValues);
        var hasXfh = headers.TryGetValue("X-Forwarded-Host", out var xfhValues);
        if (!hasXff && !hasXfh)
        {
            return true;
        }

        if (hasXfh)
        {
            foreach (var rawHost in xfhValues)
            {
                if (string.IsNullOrWhiteSpace(rawHost) || !IsLoopbackHostHeader(rawHost))
                {
                    return false;
                }
            }
        }

        if (hasXff)
        {
            var anyHop = false;
            foreach (var header in xffValues)
            {
                if (string.IsNullOrWhiteSpace(header)) { continue; }
                foreach (var hop in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!IPAddress.TryParse(hop, out var hopIp) || !IsLoopbackOrLocalContainerBridge(hopIp))
                    {
                        return false;
                    }
                    anyHop = true;
                }
            }

            if (!anyHop)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsLoopback(IPAddress address)
        => IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    private static bool IsLoopbackOrLocalContainerBridge(IPAddress address)
    {
        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (IPAddress.IsLoopback(normalized))
        {
            return true;
        }

        if (normalized.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return false;
        }

        var b = normalized.GetAddressBytes();
        // Docker Desktop / Linux bridge host-gateway addresses (172.16.0.0/12, 192.168.65.0/24).
        return (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168 && b[2] == 65);
    }

    private static bool IsLoopbackHostHeader(string rawHostHeader)
    {
        var trimmed = rawHostHeader.Trim();
        if (Uri.TryCreate($"http://{trimmed}", UriKind.Absolute, out var parsed))
        {
            return string.Equals(parsed.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                || (IPAddress.TryParse(parsed.Host, out var hostIp) && IsLoopback(hostIp));
        }

        return false;
    }

    private static string? RouteBrain(HttpContext http)
        => http.Request.RouteValues.TryGetValue("brainId", out var value)
            && value is string { Length: > 0 } brain
            && BrainId.IsValid(brain)
                ? brain
                : null;
}
