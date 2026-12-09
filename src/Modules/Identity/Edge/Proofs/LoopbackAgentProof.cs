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
/// Every other deployment composes this proof too; it simply never answers there.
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
            || !IPAddress.IsLoopback(ip))
        {
            return null;
        }

        var login = AccountSession.DefaultLogin;
        return edge.Person(login, login, new BrainId(AccountSession.DefaultBrain(login, null)));
    }
}
