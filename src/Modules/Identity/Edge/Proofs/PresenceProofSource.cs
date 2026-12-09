using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Edge.Proofs;

/// <summary>The local-machine presence token (<c>X-IntoChat-Presence</c> or the presence cookie), Open posture only.</summary>
internal sealed class PresenceProofSource(IOptions<AuthOptions> auth, IPresenceProof presenceProof, EdgeAuthority edge) : ICallerProof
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
