using System.Globalization;
using System.Security.Claims;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.External;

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
            .AddCookie(ExternalCookieScheme, ConfigureExternalCookie)
            .AddGoogle(Scheme, ConfigureGoogleOptions);
        services.AddSingleton<IPostConfigureOptions<GoogleOptions>, GoogleOptionsPostConfigurer>();
    }

    private static void ConfigureExternalCookie(CookieAuthenticationOptions options)
    {
        options.Cookie.Name = ExternalCookieScheme;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
    }

    private static void ConfigureGoogleOptions(GoogleOptions options)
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
        if (!TryExtractVerifiedGoogleIdentity(external, auth.Value, out var email, out var displayName, out var picture, out var returnUrl))
        {
            return Failed();
        }

        var principalId = ExternalSignIn.PrincipalOf(IssuerName, email);
        if (!await IsAllowedForRegistrationAsync(http, auth.Value, email, principalId).ConfigureAwait(false)) { return InviteOnly(); }

        var (member, claimedInPlace, newBrain) = await ExternalSignIn.ResolveMemberAsync(http, births, principalId, displayName, http.RequestAborted).ConfigureAwait(false);
        await IssueGoogleSessionAsync(http, member, email, displayName, picture, clock).ConfigureAwait(false);
        logs.CreateLogger(typeof(GoogleOAuthSignIn)).LogInformation("Google OAuth sign-in for {Principal} ({Outcome})",
            principalId, claimedInPlace ? "claimed ephemeral brain in-place" : (newBrain ? "new brain" : "existing brain"));
        return Results.Redirect(returnUrl);
    }

    private static bool TryExtractVerifiedGoogleIdentity(
        AuthenticateResult external, AuthOptions auth, out string email, out string displayName, out string? picture, out string returnUrl)
    {
        email = string.Empty;
        displayName = string.Empty;
        picture = null;
        returnUrl = "/";
        if (!external.Succeeded
            || external.Principal is not { } principal
            || !string.Equals(principal.FindFirst("email_verified")?.Value, "true", StringComparison.OrdinalIgnoreCase)
            || ExternalSignInTicket.NormalizeEmail(principal.FindFirstValue(ClaimTypes.Email)) is not { } normalizedEmail)
        {
            return false;
        }

        returnUrl = external.Properties?.Items.TryGetValue("returnUrl", out var destination) == true ? destination ?? "/" : "/";
        if (!new ReturnUrlValidator(auth.ExternalReturnOrigins).IsAllowed(returnUrl)) { return false; }

        email = normalizedEmail;
        var rawName = principal.FindFirstValue(ClaimTypes.Name);
        displayName = string.IsNullOrWhiteSpace(rawName) ? email : rawName.Trim();
        picture = ExternalSignInTicket.NormalizePictureUrl(principal.FindFirstValue("picture"));
        return true;
    }

    private static async Task<bool> IsAllowedForRegistrationAsync(HttpContext http, AuthOptions auth, string email, string principalId)
    {
        if (http.RequestServices.GetService<BrainClaimService>() is not null)
        {
            var provisioning = http.RequestServices.GetRequiredService<IIdentityClient>();
            var existing = await provisioning.CompleteRegistration(principalId).WaitAsync(http.RequestAborted).ConfigureAwait(false);
            if (existing is null && !(auth.Google?.IsEmailAllowedToRegister(email) ?? true)) { return false; }
        }

        return true;
    }

    private static Task IssueGoogleSessionAsync(
        HttpContext http, Member member, string email, string displayName, string? pictureUrl, TimeProvider clock)
    {
        var sessionClaims = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ExternalSignIn.AmrClaim] = "google",
            [ExternalSignIn.AuthTimeClaim] = clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            [ExternalSignIn.IssuerClaim] = IssuerName,
            [ExternalSignIn.EmailClaim] = email,
            [ExternalSignIn.DisplayNameClaim] = displayName,
        };
        if (pictureUrl is not null) { sessionClaims[ExternalSignIn.PictureClaim] = pictureUrl; }

        return http.RequestServices.GetRequiredService<ISessionIssuer>()
            .IssueAsync(http, new SessionRequest { Member = member, Claims = sessionClaims }, http.RequestAborted);
    }

    private static IResult Failed() => Results.Redirect("/?auth_error=google");
    private static IResult InviteOnly() => Results.Redirect("/?auth_error=invite_only");

    private sealed class GoogleOptionsPostConfigurer(IOptions<AuthOptions> auth) : IPostConfigureOptions<GoogleOptions>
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
