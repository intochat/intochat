using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.External;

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
        HttpContext http, [FromServices] TrustedIssuerKeys issuers, [FromServices] AuthorityNeurons neurons,
        [FromServices] IBrainBirths births, [FromServices] TimeProvider clock, [FromServices] IOptions<AuthOptions> auth,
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

        var claims = await VerifyAndConsumeTicketAsync(http, issuers, neurons, clock, log).ConfigureAwait(false);
        if (claims is null) { return InvalidTicketResult(); }

        await SignInVerifiedClaimsAsync(http, claims, births, clock).ConfigureAwait(false);
        return Results.Redirect(returnUrl);
    }

    private static async Task<ExternalSignInClaims?> VerifyAndConsumeTicketAsync(
        HttpContext http, TrustedIssuerKeys issuers, AuthorityNeurons neurons, TimeProvider clock, ILogger log)
    {
        var claims = ExternalSignInTicket.Verify(http.Request.Query["t"].FirstOrDefault(), issuers.Of, clock);
        if (claims is null) { log.LogInformation("External sign-in refused: ticket did not verify"); return null; }
        if (!await ConsumeTicketJtiAsync(neurons, claims, http.RequestAborted).ConfigureAwait(false))
        {
            log.LogWarning("External sign-in refused: ticket from {Issuer} was already redeemed", claims.Issuer);
            return null;
        }

        return claims;
    }

    private static IResult InvalidTicketResult()
        => Results.Json(new IdentityCodePayload(InvalidCode), IdentityJsonContext.Default.IdentityCodePayload, statusCode: StatusCodes.Status400BadRequest);

    private static async Task<bool> ConsumeTicketJtiAsync(AuthorityNeurons neurons, ExternalSignInClaims claims, CancellationToken ct)
    {
        using (neurons.Own())
        {
            return await neurons.ExternalTicketReplay(claims.Issuer, claims.Jti).Consume(claims.Jti, claims.ExpiresAt).WaitAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task SignInVerifiedClaimsAsync(HttpContext http, ExternalSignInClaims claims, IBrainBirths births, TimeProvider clock)
    {
        var email = ExternalSignInTicket.NormalizeEmail(claims.Email)!;
        var principalId = PrincipalOf(claims.Issuer, email);
        var displayName = string.IsNullOrWhiteSpace(claims.Name) ? email : claims.Name.Trim();
        var (member, _, _) = await ResolveMemberAsync(http, births, principalId, displayName, http.RequestAborted).ConfigureAwait(false);

        var sessionClaims = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [AmrClaim] = claims.Amr,
            [AuthTimeClaim] = clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            [IssuerClaim] = claims.Issuer,
            [EmailClaim] = email,
            [DisplayNameClaim] = displayName,
        };
        if (!string.IsNullOrWhiteSpace(claims.Picture)) { sessionClaims[PictureClaim] = claims.Picture; }

        await http.RequestServices.GetRequiredService<ISessionIssuer>()
            .IssueAsync(http, new SessionRequest { Member = member, Claims = sessionClaims }, http.RequestAborted)
            .ConfigureAwait(false);
    }

    internal static async Task<(Member Member, bool ClaimedInPlace, bool NewBrain)> ResolveMemberAsync(
        HttpContext http,
        IBrainBirths births,
        string principalId,
        string displayName,
        CancellationToken ct)
    {
        var claimService = http.RequestServices.GetService<BrainClaimService>();
        if (claimService is not null && await claimService.TryClaimFromSessionAsync(http, principalId, displayName, ct).ConfigureAwait(false) is { } claimed)
        {
            return (claimed, true, false);
        }

        var provisioning = http.RequestServices.GetRequiredService<IIdentityClient>();
        BrainProvision provision;
        try
        {
            provision = await provisioning.CompleteRegistration(principalId).WaitAsync(ct).ConfigureAwait(false)
                ?? await provisioning.RegisterPrincipal(principalId, displayName).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            provision = await provisioning.CompleteRegistration(principalId).WaitAsync(ct).ConfigureAwait(false)
                ?? throw new InvalidOperationException("External principal registration did not complete.");
        }

        var member = await births.Born(provision).WaitAsync(ct).ConfigureAwait(false);
        return (member, false, provision.NewBrain);
    }
}
