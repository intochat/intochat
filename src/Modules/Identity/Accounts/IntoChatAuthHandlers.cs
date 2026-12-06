using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

/// <summary>
/// ASP.NET Core authentication scheme names for IntoChat OS.
/// </summary>
public static class IntoChatAuthSchemes
{
    public const string Policy = "IntoChatOS.Policy";
    public const string Basic = "IntoChatOS.Basic";
    public const string LocalOwner = "IntoChatOS.LocalOwner";
}

/// <summary>
/// Domain value object representing an authenticated caller resolved at the HTTP edge.
/// </summary>
public sealed record CallerIdentity(string PrincipalId, string AccountId, string BrainId, string Scheme);

/// <summary>
/// Authenticates the configured Basic bootstrap credential using constant-time comparison.
/// Never emits a WWW-Authenticate challenge header so browser native prompts do not race the login UI.
/// </summary>
public sealed class BasicBootstrapAuthHandler(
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

/// <summary>
/// Authenticates local Open-posture callers:
/// - Explicit PresenceProof header or same-origin PresenceProof cookie (browser/desktop shell).
/// - Direct loopback non-browser requests (MCP clients, CLI tools, Aspire dev probes) without CSRF headers.
/// </summary>
public sealed class LocalOwnerAuthHandler(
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

        // Direct loopback non-browser clients (e.g. MCP, CLI, local dev tools) authenticate as OpenOwner.
        // Browser requests carrying Origin or Sec-Fetch-Site must present a PresenceProof for CSRF defense.
        if (IsDirectLoopbackNonBrowserRequest(Context))
        {
            return Task.FromResult(AuthenticateResult.Success(OwnerTicket()));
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

    internal static bool IsDirectLoopbackNonBrowserRequest(HttpContext context)
    {
        // In Open posture, OpenPostureLoopback already restricts the host to loopback (unless explicitly opted in).
        // Safe GET/HEAD navigations without Origin (e.g. Aspire Dashboard -> /relate/, /devui/, /orleans/)
        // and non-browser clients (MCP, CLI) authenticate as OpenOwner; state-changing cross-site browser requests still require PresenceProof.
        var headers = context.Request.Headers;
        var isSafeRead = HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method);
        if (isSafeRead && !headers.ContainsKey("Origin"))
        {
            return true;
        }

        return !headers.ContainsKey("Origin") && !headers.ContainsKey("Sec-Fetch-Site");
    }
}
