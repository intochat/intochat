using System.Globalization;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Modules.Identity.Accounts;

/// <summary>
/// Day-0 instant boot middleware: when <see cref="AuthOptions.Day0EphemeralTry"/> is enabled, an unauthenticated
/// browser visitor opening <c>GET /</c> (or <c>/auth/check</c>, <c>/identity/session</c>, <c>/identity/residency</c>)
/// automatically receives an <c>HttpOnly</c>, <c>SameSite=Lax</c> (and <c>Secure</c> on HTTPS) ephemeral session cookie
/// bound to a fresh in-memory <c>Ephemeral</c> brain, landing directly in the OS desktop with zero login wall.
/// </summary>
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
            if (ShouldBootstrap(context.Request))
            {
                var continuePipeline = await TryMintIfUnauthenticatedAsync(context, logger).ConfigureAwait(false);
                if (!continuePipeline) { return; }
            }
            await next(context).ConfigureAwait(false);
        });

        return app;
    }

    internal static bool ShouldBootstrap(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method)) { return false; }

        // Never hijack explicit Authorization (Basic/Bearer) or Open-posture local presence callers.
        if (request.Headers.Authorization.Count > 0) { return false; }
        if (request.Headers.ContainsKey(PresenceProof.HeaderName) || request.Cookies.ContainsKey(PresenceProof.CookieName)) { return false; }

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
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("/join/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var code = path["/join/".Length..].Trim('/');
        return code.Length is >= 3 and <= 200 && !code.Contains('/', StringComparison.Ordinal);
    }

    private static bool IsBrowserNavigation(HttpRequest request)
    {
        // Reject explicit non-navigation Fetch Metadata (e.g. fetch/XHR/subresource) even if Accept mentions text/html.
        if (request.Headers.TryGetValue("Sec-Fetch-Mode", out var fetchMode)
            && !string.IsNullOrWhiteSpace(fetchMode)
            && !string.Equals(fetchMode.ToString(), "navigate", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Browsers navigating to / or /index.html explicitly advertise text/html in Accept;
        // stateless probes/crawlers typically send no Accept header, Accept: */*, or Accept: application/json.
        var accept = request.GetTypedHeaders().Accept;
        if (accept is null || accept.Count == 0) { return false; }
        foreach (var mediaType in accept)
        {
            if (mediaType.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase)
                && mediaType.Quality is not 0.0)
            {
                return true;
            }
        }
        return false;
    }

    internal static async Task<bool> TryMintIfUnauthenticatedAsync(HttpContext context, ILogger? logger = null)
    {
        var services = context.RequestServices;
        var ephemeral = services.GetService<EphemeralBrainRegistry>();
        var births = services.GetService<IBrainBirths>();
        var issuer = services.GetService<ISessionIssuer>();
        if (ephemeral is null || births is null || issuer is null) { return true; }

        // Authenticate cookie explicitly because this middleware runs before UseStaticWebShell & UseAuthentication.
        var user = context.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            var result = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
            if (result.Succeeded && result.Principal is not null)
            {
                user = result.Principal;
                context.User = user;
            }
        }

        if (user.Identity?.IsAuthenticated == true)
        {
            var existingPrincipal = SessionPrincipal.PrincipalId(user);
            var existingBrain = user.FindFirst(SessionClaims.Brain)?.Value ?? existingPrincipal;
            if (!string.IsNullOrWhiteSpace(existingPrincipal))
            {
                // Keep any durable session or still-live ephemeral session untouched.
                if (!GuestSurface.IsGuestPrincipal(existingPrincipal))
                {
                    return true;
                }
                if (!string.IsNullOrWhiteSpace(existingBrain) && ephemeral.Contains(existingBrain))
                {
                    ephemeral.Touch(existingBrain);
                    return true;
                }
                // Check if this try-* brain was promoted or persisted externally.
                var identity = services.GetService<IIdentityClient>();
                if (identity is not null && !string.IsNullOrWhiteSpace(existingBrain)
                    && await identity.BrainExists(existingBrain).WaitAsync(context.RequestAborted).ConfigureAwait(false))
                {
                    return true;
                }
                // Otherwise the ephemeral brain expired/evicted — seamlessly mint a fresh one below.
            }
        }

        // Rate-limit ephemeral mints per IP prefix (/24 IPv4 or /64 IPv6).
        var throttle = services.GetService<MintThrottle>();
        if (throttle is not null && !await throttle.AllowAsync("ephemeral:" + IpPrefix.Truncate(context.Connection.RemoteIpAddress?.ToString()), context.RequestAborted).ConfigureAwait(false))
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return false;
        }

        var record = ephemeral.Mint();
        await births.BornEphemeral(record.Owner, record.Residency).WaitAsync(context.RequestAborted).ConfigureAwait(false);

        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var now = clock.GetUtcNow();
        var request = new SessionRequest
        {
            Member = record.Owner,
            Claims = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["amr"] = AmrValue,
                ["auth_time"] = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            },
            Lifetime = record.Residency.IdleTtl,
        };
        context.Response.Headers.CacheControl = "no-store";
        context.Response.OnStarting(static state =>
        {
            ((HttpContext)state).Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        }, context);
        await issuer.IssueAsync(context, request, context.RequestAborted).ConfigureAwait(false);

        // Stamp context.User and stash in Items so UseAuthentication cannot overwrite it with a stale evicted cookie.
        var mintedUser = AccountSession.SessionUser(
            services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>()
                .Guest(record.Owner.PrincipalId, record.Owner.AccountId, new DigitalBrain.BrainId(record.BrainId)));
        context.User = mintedUser;
        context.Items[MintedPrincipalItemKey] = mintedUser;

        (logger ?? NullLogger.Instance).LogInformation("Day-0 ephemeral brain {BrainId} minted in RAM", record.BrainId);
        return true;
    }
}
