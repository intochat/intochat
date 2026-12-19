using System.Globalization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

public static class Day0EphemeralBootstrap
{
    public const string AmrValue = "ephemeral";
    internal const string MintedPrincipalItemKey = "IntoChat.OS.Day0EphemeralBootstrap.MintedPrincipal";
    private const string MiddlewareAppliedKey = "IntoChat.OS.Day0EphemeralBootstrap.Applied";

    internal sealed class MintThrottle(IRequestThrottle inner)
    {
        public async ValueTask<bool> AllowAsync(string key, CancellationToken ct)
            => (await inner.HitAsync(key, ct).ConfigureAwait(false)).Allowed;
    }

    public static WebApplication UseDay0EphemeralBootstrap(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!((IApplicationBuilder)app).Properties.TryAdd(MiddlewareAppliedKey, true)) { return app; }

        var auth = app.Services.GetRequiredService<IOptions<AuthOptions>>().Value;
        if (!auth.Day0EphemeralTry) { return app; }

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Day0EphemeralBootstrap));
        app.Use(async (context, next) =>
        {
            if (ShouldBootstrap(context.Request) && !await TryMintIfUnauthenticatedAsync(context, logger).ConfigureAwait(false)) { return; }
            await next(context).ConfigureAwait(false);
        });
        return app;
    }

    internal static bool ShouldBootstrap(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method)
            || request.Headers.Authorization.Count > 0
            || request.Headers.ContainsKey(PresenceProof.HeaderName)
            || request.Cookies.ContainsKey(PresenceProof.CookieName))
        {
            return false;
        }

        var path = request.Path.Value;
        if (string.Equals(path, "/", StringComparison.Ordinal)
            || string.Equals(path, "/index.html", StringComparison.OrdinalIgnoreCase)
            || IsShareableJoinPath(path))
        {
            return IsBrowserNavigation(request);
        }

        return string.Equals(path, AccountSession.CheckPath, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, "/identity/session", StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, "/identity/residency", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsShareableJoinPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("/join/", StringComparison.OrdinalIgnoreCase)) { return false; }
        var code = path["/join/".Length..].Trim('/');
        return code.Length is >= 3 and <= 200 && !code.Contains('/', StringComparison.Ordinal);
    }

    private static bool IsBrowserNavigation(HttpRequest request)
    {
        if (request.Headers.TryGetValue("Sec-Fetch-Mode", out var fetchMode)
            && !string.IsNullOrWhiteSpace(fetchMode)
            && !string.Equals(fetchMode.ToString(), "navigate", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var accept = request.GetTypedHeaders().Accept;
        return accept is { Count: > 0 }
            && accept.Any(mt => mt.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase) && mt.Quality is not 0.0);
    }

    internal static async Task<bool> TryMintIfUnauthenticatedAsync(HttpContext context, ILogger? logger = null)
    {
        var services = context.RequestServices;
        var ephemeral = services.GetService<EphemeralBrainRegistry>();
        var births = services.GetService<IBrainBirths>();
        var issuer = services.GetService<ISessionIssuer>();
        if (ephemeral is null || births is null || issuer is null) { return true; }

        if (await HasLiveAuthenticatedSessionAsync(context, services, ephemeral).ConfigureAwait(false)) { return true; }
        if (!await AllowMintRateAsync(context, services).ConfigureAwait(false)) { return false; }

        await MintAndIssueGuestSessionAsync(context, services, ephemeral, births, issuer, logger).ConfigureAwait(false);
        return true;
    }

    private static async Task<bool> HasLiveAuthenticatedSessionAsync(HttpContext context, IServiceProvider services, EphemeralBrainRegistry ephemeral)
    {
        var user = context.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            var result = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
            if (result.Succeeded && result.Principal is not null) { user = context.User = result.Principal; }
        }

        if (user.Identity?.IsAuthenticated != true) { return false; }
        var existingPrincipal = SessionPrincipal.PrincipalId(user);
        var existingBrain = user.FindFirst(SessionClaims.Brain)?.Value ?? existingPrincipal;
        if (string.IsNullOrWhiteSpace(existingPrincipal)) { return false; }
        if (!GuestSurface.IsGuestPrincipal(existingPrincipal)) { return true; }
        if (!string.IsNullOrWhiteSpace(existingBrain) && ephemeral.Contains(existingBrain)) { ephemeral.Touch(existingBrain); return true; }

        var identity = services.GetService<IIdentityClient>();
        return identity is not null && !string.IsNullOrWhiteSpace(existingBrain)
            && await identity.BrainExists(existingBrain).WaitAsync(context.RequestAborted).ConfigureAwait(false);
    }

    private static async Task<bool> AllowMintRateAsync(HttpContext context, IServiceProvider services)
    {
        var throttle = services.GetService<MintThrottle>();
        if (throttle is null || await throttle.AllowAsync("ephemeral:" + IpPrefix.Truncate(context.Connection.RemoteIpAddress?.ToString()), context.RequestAborted).ConfigureAwait(false))
        {
            return true;
        }

        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        return false;
    }

    private static async Task MintAndIssueGuestSessionAsync(
        HttpContext context, IServiceProvider services, EphemeralBrainRegistry ephemeral, IBrainBirths births, ISessionIssuer issuer, ILogger? logger)
    {
        var record = ephemeral.Mint();
        await births.BornEphemeral(record.Owner, record.Residency).WaitAsync(context.RequestAborted).ConfigureAwait(false);
        var now = (services.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow();
        var request = new SessionRequest
        {
            Member = record.Owner,
            Claims = new Dictionary<string, string>(StringComparer.Ordinal) { ["amr"] = AmrValue, ["auth_time"] = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) },
            Lifetime = record.Residency.IdleTtl,
        };
        context.Response.Headers.CacheControl = "no-store";
        context.Response.OnStarting(static state => { ((HttpContext)state).Response.Headers.CacheControl = "no-store"; return Task.CompletedTask; }, context);
        await issuer.IssueAsync(context, request, context.RequestAborted).ConfigureAwait(false);

        var mintedUser = AccountSession.SessionUser(services.GetRequiredService<EdgeAuthority>()
            .Guest(record.Owner.PrincipalId, record.Owner.AccountId, new BrainId(record.BrainId)));
        context.User = mintedUser;
        context.Items[MintedPrincipalItemKey] = mintedUser;
        (logger ?? NullLogger.Instance).LogInformation("Day-0 ephemeral brain {BrainId} minted in RAM", record.BrainId);
    }
}
