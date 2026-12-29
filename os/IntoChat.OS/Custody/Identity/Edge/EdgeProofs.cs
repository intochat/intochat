using System.Net;
using System.Net.Sockets;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Identity.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace IntoChat.Identity.Edge.Proofs;

internal sealed class BasicBootstrapProof(IOptions<AuthOptions> auth, CallerAuthority edge) : ICallerProof
{
    public string Kind => CallerProofKinds.Basic;

    public Caller? Prove(HttpContext http)
    {
        var credential = AccountSession.BasicCredential.FromOptions(auth.Value);
        if (credential is null || !credential.Matches(http.Request.Headers.Authorization))
        {
            return null;
        }

        var login = credential.NormalizedLogin;
        return edge.Person(login, login, new BrainId(AccountSession.DefaultBrain(login, null)));
    }
}

internal sealed class PresenceProofSource(IOptions<AuthOptions> auth, IPresenceProof presenceProof, CallerAuthority edge) : ICallerProof
{
    public string Kind => CallerProofKinds.Presence;

    public Caller? Prove(HttpContext http)
    {
        if (AccountSession.VerifyPresenceProof(http.Request, auth.Value.Posture, presenceProof) != AccountSession.PresenceCheckResult.Valid)
        {
            return null;
        }

        var login = AccountSession.DefaultLogin;
        return edge.Person(login, login, new BrainId(AccountSession.DefaultBrain(login, null)));
    }
}

internal sealed class LoopbackAgentProof(
    IOptions<AuthOptions> auth,
    IOptions<CallerAuthOptions> edgeOptions,
    IConfiguration configuration,
    CallerAuthority edge) : ICallerProof
{
    public string Kind => CallerProofKinds.Loopback;

    public Caller? Prove(HttpContext http)
    {
        if (!edgeOptions.Value.TrustLoopbackAgents
            || auth.Value.Posture != IdentityPosture.Open
            || !EgressHosting.IsLocalHost(configuration)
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

    private static bool IsLocalPeerOrLocalGateway(IHeaderDictionary headers)
    {
        if (headers.ContainsKey("Forwarded") || headers.ContainsKey("CF-Connecting-IP")) { return false; }

        var hasXff = headers.TryGetValue("X-Forwarded-For", out var xffValues);
        var hasXfh = headers.TryGetValue("X-Forwarded-Host", out var xfhValues);
        if (!hasXff && !hasXfh) { return true; }

        if (hasXfh && !AllLoopbackHosts(xfhValues)) { return false; }
        return !hasXff || AllLocalForwardedHops(xffValues);
    }

    private static bool AllLoopbackHosts(StringValues xfhValues)
    {
        foreach (var rawHost in xfhValues)
        {
            if (string.IsNullOrWhiteSpace(rawHost) || !IsLoopbackHostHeader(rawHost)) { return false; }
        }

        return true;
    }

    private static bool AllLocalForwardedHops(StringValues xffValues)
    {
        var anyHop = false;
        foreach (var header in xffValues)
        {
            if (string.IsNullOrWhiteSpace(header)) { continue; }
            foreach (var hop in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!IPAddress.TryParse(hop, out var hopIp) || !IsLoopbackOrLocalContainerBridge(hopIp)) { return false; }
                anyHop = true;
            }
        }

        return anyHop;
    }

    private static bool IsLoopback(IPAddress address)
        => IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    private static bool IsLoopbackOrLocalContainerBridge(IPAddress address)
    {
        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (IPAddress.IsLoopback(normalized)) { return true; }
        if (normalized.AddressFamily != AddressFamily.InterNetwork) { return false; }

        var b = normalized.GetAddressBytes();
        return (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168 && b[2] == 65);
    }

    private static bool IsLoopbackHostHeader(string rawHostHeader)
    {
        if (!Uri.TryCreate($"http://{rawHostHeader.Trim()}", UriKind.Absolute, out var parsed)) { return false; }
        return string.Equals(parsed.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(parsed.Host, out var hostIp) && IsLoopback(hostIp));
    }

    private static string? RouteBrain(HttpContext http)
        => http.Request.RouteValues.TryGetValue("brainId", out var value)
            && value is string { Length: > 0 } brain
            && BrainId.IsValid(brain)
                ? brain
                : null;
}
