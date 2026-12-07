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

    protected AuthenticationTicket OwnerTicket()
        => CreateTicket(AccountSession.DefaultLogin, AccountSession.DefaultLogin, AccountSession.DefaultLogin, Scheme.Name);
}

internal sealed class BasicBootstrapAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<AuthOptions> authOptions)
    : IntoChatSchemeHandlerBase(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var credential = AccountSession.BasicCredential.FromOptions(authOptions.Value);
        if (credential is null || !Request.Headers.TryGetValue("Authorization", out var authHeader) || authHeader.Count == 0)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!credential.Matches(authHeader[0]))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid Basic bootstrap credential."));
        }

        var login = credential.NormalizedLogin;
        return Task.FromResult(AuthenticateResult.Success(
            CreateTicket(login, login, AccountSession.DefaultBrain(login, null), Scheme.Name)));
    }
}

internal sealed class LocalOwnerAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<AuthOptions> authOptions,
    IPresenceProof? presenceProof = null)
    : IntoChatSchemeHandlerBase(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        => Task.FromResult(AccountSession.VerifyPresenceProof(Request, authOptions.Value.Posture, presenceProof) switch
        {
            AccountSession.PresenceCheckResult.Valid => AuthenticateResult.Success(OwnerTicket()),
            AccountSession.PresenceCheckResult.Invalid => AuthenticateResult.Fail("Invalid presence proof."),
            _ => AuthenticateResult.NoResult(),
        });
}

internal sealed class LocalLoopbackMcpAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<AuthOptions> authOptions,
    IPresenceProof? presenceProof = null)
    : IntoChatSchemeHandlerBase(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (authOptions.Value.Posture != IdentityPosture.Open || presenceProof is not null)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        return Context.Connection.RemoteIpAddress is { } ip && System.Net.IPAddress.IsLoopback(ip)
            ? Task.FromResult(AuthenticateResult.Success(OwnerTicket()))
            : Task.FromResult(AuthenticateResult.NoResult());
    }
}
