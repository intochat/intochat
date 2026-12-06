using System.Security.Claims;
using System.Text.Encodings.Web;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

internal sealed class BasicBootstrapAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<AuthOptions> authOptions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var credential = AccountSession.BasicCredential.FromOptions(authOptions.Value);
        if (credential is null)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!Request.Headers.TryGetValue("Authorization", out var authHeader) || authHeader.Count == 0)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!credential.Matches(authHeader[0]))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid Basic bootstrap credential."));
        }

        var login = string.Equals(credential.Username, AccountSession.DefaultLogin, StringComparison.Ordinal)
            ? AccountSession.DefaultLogin
            : credential.Username;

        var ticket = CreateTicket(login, login, AccountSession.DefaultBrain(login, null), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    internal static AuthenticationTicket CreateTicket(string principalId, string accountId, string brainId, string scheme)
    {
        var claims = new[]
        {
            new Claim(SessionClaims.Principal, principalId),
            new Claim(SessionClaims.Account, accountId),
            new Claim(SessionClaims.Brain, brainId),
        };
        var identity = new ClaimsIdentity(claims, scheme);
        return new AuthenticationTicket(new ClaimsPrincipal(identity), scheme);
    }
}

internal sealed class LocalOwnerAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<AuthOptions> authOptions,
    IPresenceProof? presenceProof = null)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (authOptions.Value.Posture != IdentityPosture.Open)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (Request.Headers.TryGetValue(PresenceProof.HeaderName, out var presenceHeaders) && presenceHeaders.Count > 0)
        {
            if (presenceHeaders.Count == 1
                && presenceProof is not null
                && presenceProof.MatchesHeader(presenceHeaders[0]))
            {
                return Task.FromResult(AuthenticateResult.Success(OwnerTicket()));
            }

            return Task.FromResult(AuthenticateResult.Fail("Invalid presence proof header."));
        }

        if (Request.Cookies.TryGetValue(PresenceProof.CookieName, out var presenceCookie)
            && !string.IsNullOrEmpty(presenceCookie))
        {
            if (presenceProof is not null
                && PresenceProofValidator.IsSameOriginRequest(Request)
                && presenceProof.MatchesCookie(presenceCookie))
            {
                return Task.FromResult(AuthenticateResult.Success(OwnerTicket()));
            }

            return Task.FromResult(AuthenticateResult.Fail("Invalid presence proof cookie."));
        }

        return Task.FromResult(AuthenticateResult.NoResult());
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    private AuthenticationTicket OwnerTicket()
        => BasicBootstrapAuthHandler.CreateTicket(
            AccountSession.DefaultLogin,
            AccountSession.DefaultLogin,
            AccountSession.DefaultLogin,
            Scheme.Name);
}

internal sealed class LocalLoopbackMcpAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<AuthOptions> authOptions,
    IPresenceProof? presenceProof = null)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (authOptions.Value.Posture != IdentityPosture.Open || presenceProof is not null)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (Context.Connection.RemoteIpAddress is { } ip && System.Net.IPAddress.IsLoopback(ip))
        {
            var ticket = BasicBootstrapAuthHandler.CreateTicket(
                AccountSession.DefaultLogin,
                AccountSession.DefaultLogin,
                AccountSession.DefaultLogin,
                Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }

        return Task.FromResult(AuthenticateResult.NoResult());
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }
}
