using System.Globalization;
using System.Security.Claims;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.External;

/// <summary>
/// Native ASP.NET Core Google OAuth 2.0 sign-in directly on an OS install (<c>/auth/google/start</c>,
/// <c>/auth/google/callback</c>, <c>/auth/google/complete</c>). Mapped only when <see cref="AuthOptions.Google"/>
/// configures non-empty <c>ClientId</c> and <c>ClientSecret</c>; promotes an active Day-0 ephemeral brain in-place
/// via <see cref="BrainClaimService"/> or provisions/loads the user's durable personal brain.
/// </summary>
internal static class GoogleOAuthSignIn
{
    public const string ExternalCookieScheme = "IntoChat.External";
    public const string Scheme = "Google";
    public const string IssuerName = "google";
    public const string StartPath = "/auth/google/start";
    public const string CallbackPath = "/auth/google/callback";
    public const string CompletePath = "/auth/google/complete";
    internal const string Unconfigured = "unconfigured";

    public static bool IsConfigured(AuthOptions? options)
        => options?.Google is { ClientId.Length: > 0, ClientSecret.Length: > 0 } google
            && !string.Equals(google.ClientId, Unconfigured, StringComparison.Ordinal)
            && !string.Equals(google.ClientSecret, Unconfigured, StringComparison.Ordinal);

    public static void Register(IServiceCollection services)
    {
        services.AddAuthentication()
            .AddCookie(ExternalCookieScheme, options =>
            {
                options.Cookie.Name = ExternalCookieScheme;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
            })
            .AddGoogle(Scheme, options =>
            {
                options.SignInScheme = ExternalCookieScheme;
                options.CallbackPath = CallbackPath;
                options.SaveTokens = false;
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.Scope.Add("email");
                options.ClaimActions.MapJsonKey("email_verified", "email_verified");
                options.ClaimActions.MapJsonKey("email_verified", "verified_email");
                options.ClaimActions.MapJsonKey("picture", "picture");
                options.Events.OnRemoteFailure = context =>
                {
                    context.Response.Redirect("/?auth_error=google");
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
            });
        services.AddSingleton<IPostConfigureOptions<GoogleOptions>, ConfigureGoogleOptions>();
    }

    public static void Map(IEndpointRouteBuilder routes)
    {
        var auth = routes.ServiceProvider.GetRequiredService<IOptions<AuthOptions>>().Value;
        if (!IsConfigured(auth)) { return; }

        routes.MapGet(StartPath, Start).AllowAnonymous().AddEndpointFilter<IpThrottleFilter>();
        routes.MapGet(CompletePath, CompleteAsync).AllowAnonymous();
        routes.MapGet(CallbackPath, static () => Results.Redirect("/?auth_error=google")).AllowAnonymous();
    }

    private static IResult Start(HttpRequest request, [FromServices] IOptions<AuthOptions> auth)
    {
        if (!IsConfigured(auth.Value)) { return Results.NotFound(); }
        var returnUrl = request.Query["returnUrl"].FirstOrDefault() ?? "/";
        if (!new ReturnUrlValidator(auth.Value.ExternalReturnOrigins).IsAllowed(returnUrl))
        {
            return Results.Json(new IdentityErrorPayload("Invalid returnUrl."), IdentityJsonContext.Default.IdentityErrorPayload, statusCode: StatusCodes.Status400BadRequest);
        }

        var properties = new AuthenticationProperties { RedirectUri = CompletePath };
        properties.Items["returnUrl"] = returnUrl;
        return Results.Challenge(properties, [Scheme]);
    }

    private static async Task<IResult> CompleteAsync(
        HttpContext http,
        [FromServices] IOptions<AuthOptions> auth,
        [FromServices] IBrainBirths births,
        [FromServices] TimeProvider clock,
        [FromServices] ILoggerFactory logs)
    {
        var external = await http.AuthenticateAsync(ExternalCookieScheme).ConfigureAwait(false);
        await http.SignOutAsync(ExternalCookieScheme).ConfigureAwait(false);

        if (!external.Succeeded
            || external.Principal is not { } principal
            || !string.Equals(principal.FindFirst("email_verified")?.Value, "true", StringComparison.OrdinalIgnoreCase)
            || ExternalSignInTicket.NormalizeEmail(principal.FindFirstValue(ClaimTypes.Email)) is not { } email)
        {
            return Failed();
        }

        var returnUrl = external.Properties?.Items.TryGetValue("returnUrl", out var destination) == true
            ? destination ?? "/"
            : "/";
        if (!new ReturnUrlValidator(auth.Value.ExternalReturnOrigins).IsAllowed(returnUrl))
        {
            return Failed();
        }

        var principalId = ExternalSignIn.PrincipalOf(IssuerName, email);
        var rawName = principal.FindFirstValue(ClaimTypes.Name);
        var displayName = string.IsNullOrWhiteSpace(rawName) ? email : rawName.Trim();
        var claimService = http.RequestServices.GetService<BrainClaimService>();

        Member member;
        var claimedInPlace = false;
        var newBrain = false;
        if (claimService is not null
            && await claimService.TryClaimFromSessionAsync(http, principalId, displayName, http.RequestAborted).ConfigureAwait(false) is { } claimed)
        {
            member = claimed;
            claimedInPlace = true;
        }
        else
        {
            var provisioning = http.RequestServices.GetRequiredService<IIdentityClient>();
            var existing = await provisioning.CompleteRegistration(principalId).WaitAsync(http.RequestAborted).ConfigureAwait(false);
            if (existing is null && !(auth.Value.Google?.IsEmailAllowedToRegister(email) ?? true))
            {
                return InviteOnly();
            }

            BrainProvision provision;
            try
            {
                provision = existing
                    ?? await provisioning.RegisterPrincipal(principalId, displayName).WaitAsync(http.RequestAborted).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                provision = await provisioning.CompleteRegistration(principalId).WaitAsync(http.RequestAborted).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("Google principal registration did not complete.");
            }

            newBrain = provision.NewBrain;
            member = await births.Born(provision).WaitAsync(http.RequestAborted).ConfigureAwait(false);
        }

        var sessionClaims = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ExternalSignIn.AmrClaim] = "google",
            [ExternalSignIn.AuthTimeClaim] = clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            [ExternalSignIn.IssuerClaim] = IssuerName,
            [ExternalSignIn.EmailClaim] = email,
            [ExternalSignIn.DisplayNameClaim] = displayName,
        };
        if (ExternalSignInTicket.NormalizePictureUrl(principal.FindFirstValue("picture")) is { } pictureUrl)
        {
            sessionClaims[ExternalSignIn.PictureClaim] = pictureUrl;
        }

        await http.RequestServices.GetRequiredService<ISessionIssuer>()
            .IssueAsync(http, new SessionRequest
            {
                Member = member,
                Claims = sessionClaims,
            }, http.RequestAborted).ConfigureAwait(false);

        logs.CreateLogger(typeof(GoogleOAuthSignIn)).LogInformation(
            "Google OAuth sign-in for {Principal} ({Outcome})",
            principalId,
            claimedInPlace ? "claimed ephemeral brain in-place" : (newBrain ? "new brain" : "existing brain"));

        return Results.Redirect(returnUrl);
    }

    private static IResult Failed() => Results.Redirect("/?auth_error=google");
    private static IResult InviteOnly() => Results.Redirect("/?auth_error=invite_only");

    private sealed class ConfigureGoogleOptions(IOptions<AuthOptions> auth) : IPostConfigureOptions<GoogleOptions>
    {
        public void PostConfigure(string? name, GoogleOptions options)
        {
            if (name != Scheme) { return; }
            var google = auth.Value.Google;
            options.ClientId = !string.IsNullOrWhiteSpace(google?.ClientId) ? google.ClientId.Trim() : Unconfigured;
            options.ClientSecret = !string.IsNullOrWhiteSpace(google?.ClientSecret) ? google.ClientSecret.Trim() : Unconfigured;
        }
    }
}
