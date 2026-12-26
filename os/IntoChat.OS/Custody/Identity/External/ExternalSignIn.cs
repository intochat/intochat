using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Identity.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.Identity.External;

internal static class ExternalSignIn
{
    public const string Path = "/identity/external";
    public const string InvalidCode = "EXTERNAL_TICKET_INVALID";
    public const string PrincipalPrefix = "ext-";
    public const string AmrClaim = "amr";
    public const string AuthTimeClaim = "auth_time";
    public const string IssuerClaim = "idp";
    public const string EmailClaim = "email";
    public const string DisplayNameClaim = "name";
    public const string PictureClaim = "picture";

    public static void Map(IEndpointRouteBuilder routes)
    {
        if (routes.ServiceProvider.GetService<TrustedIssuerKeys>() is not { Any: true }) { return; }
        routes.MapGet(Path, RedeemAsync).AllowAnonymous().AddEndpointFilter<IpThrottleFilter>();
    }

    public static string PrincipalOf(string issuer, string email)
        => PrincipalPrefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(issuer + "\n" + email)))[..32];

    private static async Task<IResult> RedeemAsync(
        HttpContext http,
        [FromServices] TrustedIssuerKeys issuers,
        [FromServices] JtiReplayGuard replay,
        [FromServices] IIdentityClient identity,
        [FromServices] IBrainBirths births,
        [FromServices] ISessionIssuer sessions,
        [FromServices] TimeProvider clock,
        [FromServices] IOptions<AuthOptions> auth,
        [FromServices] ILoggerFactory logs)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        var log = logs.CreateLogger(typeof(ExternalSignIn));

        var returnUrl = http.Request.Query["returnUrl"].FirstOrDefault() ?? "/";
        if (!new ReturnUrlValidator(auth.Value.ExternalReturnOrigins).IsAllowed(returnUrl))
        {
            log.LogInformation("External sign-in refused: return URL not allowed");
            return InvalidTicketResult();
        }

        var claims = ExternalSignInTicket.Verify(http.Request.Query["t"].FirstOrDefault(), issuers.Of, clock);
        if (claims is null)
        {
            log.LogInformation("External sign-in refused: ticket did not verify");
            return InvalidTicketResult();
        }

        if (!replay.TryConsume(claims.Issuer, claims.Jti, claims.ExpiresAt))
        {
            log.LogWarning("External sign-in refused: ticket from {Issuer} was already redeemed", claims.Issuer);
            return InvalidTicketResult();
        }

        await SignInVerifiedClaimsAsync(http, claims, identity, births, sessions, clock).ConfigureAwait(false);
        return Results.Redirect(returnUrl);
    }

    private static IResult InvalidTicketResult()
        => Results.Json(new IdentityCodePayload(InvalidCode), IdentityJsonContext.Default.IdentityCodePayload, statusCode: StatusCodes.Status400BadRequest);

    private static async Task SignInVerifiedClaimsAsync(
        HttpContext http,
        ExternalSignInClaims claims,
        IIdentityClient identity,
        IBrainBirths births,
        ISessionIssuer sessions,
        TimeProvider clock)
    {
        var email = ExternalSignInTicket.NormalizeEmail(claims.Email)!;
        var principalId = PrincipalOf(claims.Issuer, email);
        var displayName = string.IsNullOrWhiteSpace(claims.Name) ? email : claims.Name.Trim();
        var member = await ResolveMemberAsync(identity, births, principalId, displayName, http.RequestAborted).ConfigureAwait(false);

        var sessionClaims = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [AmrClaim] = claims.Amr,
            [AuthTimeClaim] = clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            [IssuerClaim] = claims.Issuer,
            [EmailClaim] = email,
            [DisplayNameClaim] = displayName,
        };
        if (!string.IsNullOrWhiteSpace(claims.Picture)) { sessionClaims[PictureClaim] = claims.Picture; }

        await sessions.IssueAsync(http, new SessionRequest { Member = member, Claims = sessionClaims }, http.RequestAborted).ConfigureAwait(false);
    }

    private static async Task<Member> ResolveMemberAsync(
        IIdentityClient identity,
        IBrainBirths births,
        string principalId,
        string displayName,
        CancellationToken ct)
    {
        BrainProvision provision;
        try
        {
            provision = await identity.CompleteRegistration(principalId).WaitAsync(ct).ConfigureAwait(false)
                ?? await identity.RegisterPrincipal(principalId, displayName).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            provision = await identity.CompleteRegistration(principalId).WaitAsync(ct).ConfigureAwait(false)
                ?? throw new InvalidOperationException("External principal registration did not complete.");
        }

        return await births.Born(provision).WaitAsync(ct).ConfigureAwait(false);
    }
}
