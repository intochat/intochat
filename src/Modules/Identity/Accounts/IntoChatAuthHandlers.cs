using System.Security.Claims;
using System.Text.Encodings.Web;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

internal abstract class IntoChatSchemeHandlerBase(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected sealed override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    internal static AuthenticationTicket CreateTicket(string principalId, string accountId, string brainId, string scheme)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(SessionClaims.Principal, principalId),
            new Claim(SessionClaims.Account, accountId),
            new Claim(SessionClaims.Brain, brainId),
        ], scheme);
        return new AuthenticationTicket(new ClaimsPrincipal(identity), scheme);
    }
}

/// <summary>
/// The one non-cookie scheme. It asks the ordered <see cref="Edge.CallerProofs"/> chain — Basic bootstrap, presence
/// proof, loopback dev — and mints a ticket for the first proof that answers. Secured, Paired and cloud hosts simply
/// never get a loopback answer.
/// </summary>
internal sealed class LocalEdgeAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    Edge.CallerProofs proofs)
    : IntoChatSchemeHandlerBase(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        => Task.FromResult(Prove());

    private AuthenticateResult Prove()
    {
        if (proofs.Prove(Context) is not { Caller.For: { } person } session)
        {
            return AuthenticateResult.NoResult();
        }

        var ticket = CreateTicket(person.Principal, person.Account, session.Caller.Brain.Value, Scheme.Name);
        if (ticket.Principal.Identity is ClaimsIdentity identity)
        {
            identity.AddClaim(new Claim(Edge.EdgeSession.ProofClaim, session.Proof));
        }

        return AuthenticateResult.Success(ticket);
    }
}
