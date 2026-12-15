using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using global::Microsoft.AspNetCore.Builder;
using global::Microsoft.AspNetCore.Http;
using global::Microsoft.Extensions.DependencyInjection;
using global::Microsoft.Extensions.Options;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Edge;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Modules.Identity.Accounts;

// The authenticated edge. A cookie session (issued by the identity endpoints) or the configured
// Basic bootstrap credential decides the principal; only the declared Open posture lets an
// anonymous request act as the synthetic owner. The resolved person is entered through EdgeAuthority for the
// rest of the request, so it travels with grain calls.
public static class AccountSession
{
    public const string DefaultLogin = IntoChat.OS.Modules.Identity.Authority.DefaultOwner.Login;
    public const string CheckPath = "/auth/check";
    public const string CapabilitiesPath = "/auth/capabilities";

    private const string BasicScheme = "Basic";

    // Generous for "user:pass" while keeping the decode buffer stack-safe.
    private const int MaxEncodedCredentialChars = 1024;

    // Probed by the shell's login screen and by container probes; never gated.
    private static readonly string[] AnonymousPaths = ["/health", "/ready", "/alive", CapabilitiesPath];

    public static WebApplication UseAccountSession(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var options = app.Services.GetRequiredService<IOptions<AuthOptions>>().Value;
        // Closed beyond loopback (NetworkSignIn): the route is not mapped there, and the path is not let through either.
        var openRegistration = NetworkSignInGuard.Configured(app.Services).OpenRegistration;

        app.Use(async (context, next) =>
        {
            if (IsAnonymous(context.Request, openRegistration))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            var currentEndpoint = context.GetEndpoint();
            if (currentEndpoint?.Metadata.GetMetadata<global::Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is not null)
            {
                if (currentEndpoint.Metadata.GetMetadata<IntoChat.OS.Host.Http.OptionalSessionMetadata>() is not null
                    && ResolveCaller(context, options) is { } optionalPrincipal
                    && !GuestSurface.Is(optionalPrincipal))
                {
                    using var optionalEntered = Edge(context).Enter(optionalPrincipal);
                    await next(context).ConfigureAwait(false);
                    return;
                }

                await next(context).ConfigureAwait(false);
                return;
            }

            var principal = ResolveCaller(context, options);
            if (principal is null)
            {
                if (IsNativeGrpcRequest(context.Request))
                {
                    // Native HTTP/2 gRPC clients (C++20 DRM shell / Grpc.Net.Client over UDS) expect trailers-only
                    // grpc-status: 16 (Unauthenticated) rather than a bare HTTP 401 without grpc-status.
                    context.Response.StatusCode = StatusCodes.Status200OK;
                    context.Response.ContentType = "application/grpc";
                    context.Response.Headers["grpc-status"] = "16";
                    context.Response.Headers["grpc-message"] = "Unauthenticated.";
                    return;
                }

                // No WWW-Authenticate: the browser's native Basic prompt would race the Flutter
                // login screen and cannot be dismissed from inside the app.
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            // However a guest identity was made, it passes only the endpoints marked for guests.
            // Unmatched routes (endpoint is null) fall through cleanly to 404 / static SPA fallback
            // rather than falsely returning 403 just because the visitor carries a try-* cookie.
            var endpoint = context.GetEndpoint();
            if (GuestSurface.Is(principal) && endpoint is not null && !IsGuestAllowed(endpoint))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            if (GuestSurface.Is(principal))
            {
                context.RequestServices.GetService<DigitalBrain.Brains.IBrainResidencyRegistry>()?.Touch(principal.Brain.Value);
            }

            using var entered = Edge(context).Enter(principal);
            // The framework's session surfaces (the journal tail among them) ask for an authenticated user with the principal
            // claim, as a cookie session carries. The Basic operator and the Open owner have no cookie, so those routes alone are
            // shown the resolved caller as that user. Any other route still sees an unauthenticated user for them: the runtime
            // observation and the circle invitation read that as "not a real session" on purpose.
            if (context.User.Identity?.IsAuthenticated != true && endpoint?.Metadata.GetMetadata<FrameworkSurface>() is not null)
            {
                context.User = SessionUser(principal);
            }

            await next(context).ConfigureAwait(false);
        });

        return app;
    }

    private static bool IsNativeGrpcRequest(HttpRequest request)
        => request.ContentType is { } ct
            && ct.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase)
            && !ct.StartsWith("application/grpc-web", StringComparison.OrdinalIgnoreCase);

    private static bool IsGuestAllowed(Endpoint endpoint)
        => endpoint.Metadata.GetMetadata<DigitalBrain.Runtime.Http.BrainRouteGroups.GuestClosed>() is null
            && (endpoint.Metadata.GetMetadata<GuestSurface.Door>() is not null
                || endpoint.Metadata.GetMetadata<DigitalBrain.Runtime.Http.BrainRouteGroups.GuestBrainDoor>() is not null);

    // Marks the endpoints of the framework's module HTTP surfaces group (ModuleEndpoints).
    internal sealed class FrameworkSurface
    {
        public static readonly FrameworkSurface Instance = new();
    }

    internal const string LocalSessionScheme = "IntoChatOS.LocalCaller";

    // The user a cookie session would have been for this caller: the same claim names the framework's membership check reads.
    public static ClaimsPrincipal SessionUser(Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var person = caller.For ?? throw new UnauthorizedAccessException("Only a caller acting for a person has a session user.");
        return new(new ClaimsIdentity(
        [
            new Claim(DigitalBrain.Capabilities.Identity.SessionClaims.Principal, person.Principal),
            new Claim(DigitalBrain.Capabilities.Identity.SessionClaims.Account, person.Account),
            new Claim(DigitalBrain.Capabilities.Identity.SessionClaims.Brain, caller.Brain.Value),
        ], LocalSessionScheme));
    }

    // One resolver for the whole edge: an already-authenticated principal (cookie, or the LocalEdge scheme), else the
    // ordered proof chain. Hosts that never registered the edge (bare unit hosts) keep the legacy direct resolution.
    public static Caller? ResolveCaller(HttpContext context, AuthOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);

        if (FromUser(context) is { } userCaller)
        {
            EdgeSession.Set(context, new EdgeSession(userCaller, ProofOf(context)));
            return userCaller;
        }

        // Hosts that compose the edge always register EdgeAuthority; a bare unit host that did not keeps the legacy path.
        var services = context.RequestServices;
        if (services?.GetService<EdgeAuthority>() is not null
            && services.GetService<CallerProofs>() is { } proofs)
        {
            if (proofs.Prove(context) is not { } proved) { return null; }
            EdgeSession.Set(context, proved);
            return proved.Caller;
        }

        var resolved = ResolvePrincipal(context, options.Posture, BasicCredential.FromOptions(options));
        if (resolved is not null)
        {
            EdgeSession.Set(context, new EdgeSession(resolved, CallerProofKinds.Declared));
        }

        return resolved;
    }

    // The authenticated principal — including the Day0 minted session — as the caller it names. No credential parsing.
    public static Caller? FromUser(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var user = context.Items.TryGetValue(Day0EphemeralBootstrap.MintedPrincipalItemKey, out var minted) && minted is ClaimsPrincipal mintedPrincipal
            ? mintedPrincipal
            : context.User;
        if (user.Identity?.IsAuthenticated != true) { return null; }

        var principalId = DigitalBrain.Runtime.Http.SessionPrincipal.PrincipalId(user);
        if (string.IsNullOrWhiteSpace(principalId)) { return null; }

        var accountId = user.FindFirst(SessionClaims.Account)?.Value ?? principalId;
        var claimBrain = user.FindFirst(SessionClaims.Brain)?.Value;
        return Build(principalId, accountId, context, claimBrain);
    }

    private static string ProofOf(HttpContext context)
        => context.User.FindFirst(EdgeSession.ProofClaim)?.Value ?? CallerProofKinds.Cookie;

    // The one seam for "which brain is this caller using": the session may declare a brain, else
    // the owner brain that both the synthetic Open owner and the configured Basic operator are
    // members of. Registered users always carry the brain claim (IdentityHostOptions.BrainClaim), so they never fall back.
    internal static string DefaultBrain(string accountId, string? claimBrain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        return claimBrain is { Length: > 0 } ? claimBrain : DefaultLogin;
    }

    // The session's claim names: the host's identity options, or their defaults on a host that never bound them.
    internal static IdentityHostOptions IdentityOf(HttpContext context)
        => context.RequestServices?.GetService<IOptions<IdentityHostOptions>>()?.Value ?? DefaultIdentity;

    private static readonly IdentityHostOptions DefaultIdentity = new();

    // The member a sign-in just proved, stamped exactly as their next authenticated request will be.
    internal static Caller ForMember(EdgeAuthority edge, Member member)
    {
        ArgumentNullException.ThrowIfNull(edge);
        ArgumentNullException.ThrowIfNull(member);
        return edge.Person(member.PrincipalId, member.AccountId, new BrainId(member.BrainId));
    }

    private static EdgeAuthority Edge(HttpContext context) => context.RequestServices.GetRequiredService<EdgeAuthority>();

    private static Caller? ResolvePrincipal(HttpContext context, IdentityPosture? posture, BasicCredential? credential)
    {
        if (FromUser(context) is { } userCaller) { return userCaller; }

        if (credential is not null && credential.Matches(context.Request.Headers.Authorization))
        {
            var login = credential.NormalizedLogin;
            return Build(login, login, context);
        }

        return VerifyPresenceProof(context.Request, posture, context.RequestServices?.GetService<IPresenceProof>()) == PresenceCheckResult.Valid
            ? Build(DefaultLogin, DefaultLogin, context)
            : null;
    }

    internal enum PresenceCheckResult { Absent, Valid, Invalid }

    private static readonly string[] ForwardingHeaderNames = ["X-Forwarded-For", "Forwarded", "X-Original-For"];

    internal static PresenceCheckResult VerifyPresenceProof(HttpRequest request, IdentityPosture? posture, IPresenceProof? presenceProof)
    {
        if (posture != IdentityPosture.Open)
        {
            return PresenceCheckResult.Absent;
        }

        if (request.HttpContext.Features.Get<IntoChat.OS.Host.Http.IUnixPeerIdentityFeature>() is { IsUnixDomainSocket: true } udsFeature)
        {
            if (ForwardingHeaderNames.Any(request.Headers.ContainsKey))
            {
                return PresenceCheckResult.Invalid;
            }

            if (OperatingSystem.IsLinux() && udsFeature.Peer is null)
            {
                return PresenceCheckResult.Invalid;
            }
        }

        if (request.Headers.TryGetValue(PresenceProof.HeaderName, out var presenceHeaders) && presenceHeaders.Count > 0)
        {
            return presenceHeaders.Count == 1 && presenceProof is not null && presenceProof.MatchesHeader(presenceHeaders[0])
                ? PresenceCheckResult.Valid
                : PresenceCheckResult.Invalid;
        }

        if (request.Cookies.TryGetValue(PresenceProof.CookieName, out var presenceCookie) && !string.IsNullOrEmpty(presenceCookie))
        {
            return presenceProof is not null
                && PresenceProofValidator.IsSameOriginRequest(request)
                && presenceProof.MatchesCookie(presenceCookie)
                    ? PresenceCheckResult.Valid
                    : PresenceCheckResult.Invalid;
        }

        return PresenceCheckResult.Absent;
    }

    private static Caller? Build(string principalId, string accountId, HttpContext context, string? claimBrain = null)
    {
        var brainId = context.Request.RouteValues.TryGetValue("brainId", out var routeBrain)
            && routeBrain is string { Length: > 0 } brainValue
                ? brainValue
                : DefaultBrain(accountId, claimBrain);
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        // A route naming no valid brain identifies no caller.
        if (!BrainId.IsValid(brainId)) { return null; }
        var edge = Edge(context);
        var brain = new BrainId(brainId);
        // A guest never inherits Actor.Person: it is stamped as the guest app.
        return GuestSurface.IsGuestPrincipal(principalId) ? edge.Guest(principalId, accountId, brain) : edge.Person(principalId, accountId, brain);
    }

    private static bool IsAnonymous(HttpRequest request, bool openRegistration)
    {
        // Preflight carries no Authorization header by design; CORS answers it.
        if (HttpMethods.IsOptions(request.Method))
        {
            return true;
        }

        // The login, session, and residency endpoints exist to establish or inspect the session the gate would require.
        var requested = request.Path.Value?.ToLowerInvariant();
        if (requested is "/identity/session" or "/identity/residency" or "/identity/logout" or PresenceProof.ExchangePath)
        {
            return true;
        }

        if (requested is "/identity/login" && IdentityOf(request.HttpContext).BuiltInPasswordEndpoints)
        {
            return true;
        }

        if (requested is "/identity/register" && openRegistration)
        {
            return true;
        }

        foreach (var path in AnonymousPaths)
        {
            if (request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal sealed class BasicCredential
    {
        private readonly byte[] _expected;

        private BasicCredential(string username, string password)
            => _expected = Encoding.UTF8.GetBytes($"{username}:{password}");

        public string Username { get; private init; } = "";

        public string NormalizedLogin => string.Equals(Username, DefaultLogin, StringComparison.Ordinal) ? DefaultLogin : Username;

        public static BasicCredential? FromOptions(AuthOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            var username = options.Username;
            var password = options.Password;

            return string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password)
                ? null
                : new BasicCredential(username, password) { Username = username };
        }

        public bool Matches(string? authorizationHeader)
        {
            if (string.IsNullOrEmpty(authorizationHeader))
            {
                return false;
            }

            var separator = authorizationHeader.IndexOf(' ');
            if (separator <= 0
                || !authorizationHeader.AsSpan(0, separator).Equals(BasicScheme, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var encoded = authorizationHeader.AsSpan(separator + 1).Trim();

            // Bounded before the stackalloc: the header length is attacker-controlled.
            if (encoded.Length is 0 or > MaxEncodedCredentialChars)
            {
                return false;
            }

            Span<byte> presented = stackalloc byte[MaxEncodedCredentialChars / 4 * 3];
            if (!Convert.TryFromBase64Chars(encoded, presented, out var written))
            {
                return false;
            }

            // FixedTimeEquals over the whole "user:pass" pair: no length or prefix leak.
            return CryptographicOperations.FixedTimeEquals(presented[..written], _expected);
        }
    }
}
