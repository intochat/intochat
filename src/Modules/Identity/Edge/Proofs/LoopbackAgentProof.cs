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
            || !IPAddress.IsLoopback(ip)
            || IsRelayed(http.Request.Headers))
        {
            return null;
        }

        var login = AccountSession.DefaultLogin;
        var brain = RouteBrain(http) ?? AccountSession.DefaultBrain(login, null);
        return edge.Person(login, login, new BrainId(brain));
    }

    // The peer is loopback for every request a local proxy or tunnel forwards; those are not the owner's own process.
    private static bool IsRelayed(IHeaderDictionary headers)
        => headers.ContainsKey("X-Forwarded-For")
            || headers.ContainsKey("X-Forwarded-Host")
            || headers.ContainsKey("Forwarded");

    private static string? RouteBrain(HttpContext http)
        => http.Request.RouteValues.TryGetValue("brainId", out var value)
            && value is string { Length: > 0 } brain
            && BrainId.IsValid(brain)
                ? brain
                : null;
}
