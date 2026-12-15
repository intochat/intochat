using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Edge.Proofs;

/// <summary>The bootstrap operator credential (<c>IntoChatOS:Auth:Username/Password</c>).</summary>
internal sealed class BasicBootstrapProof(IOptions<AuthOptions> auth, EdgeAuthority edge) : ICallerProof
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
