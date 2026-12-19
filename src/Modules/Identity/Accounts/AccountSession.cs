using System.Security.Claims;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Modules.Identity.Authority;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Edge;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

public static partial class AccountSession
{
    public const string DefaultLogin = DefaultOwner.Login;
    public const string CheckPath = "/auth/check";
    public const string CapabilitiesPath = "/auth/capabilities";

    internal const string LocalSessionScheme = "IntoChatOS.LocalCaller";
    private static readonly IdentityHostOptions DefaultIdentity = new();
    private static readonly string[] AnonymousPaths = ["/health", "/ready", "/alive", CapabilitiesPath];

    internal sealed class FrameworkSurface
    {
        public static readonly FrameworkSurface Instance = new();
    }

    public static WebApplication UseAccountSession(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var options = app.Services.GetRequiredService<IOptions<AuthOptions>>().Value;
        var openRegistration = NetworkSignInGuard.Configured(app.Services).OpenRegistration;
        app.Use((context, next) => ProcessSessionAsync(context, next, options, openRegistration));
        return app;
    }

    private static async Task ProcessSessionAsync(HttpContext context, RequestDelegate next, AuthOptions options, bool openRegistration)
    {
        if (IsAnonymous(context.Request, openRegistration)) { await next(context).ConfigureAwait(false); return; }

        var currentEndpoint = context.GetEndpoint();
        if (currentEndpoint?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            await PassAllowAnonymousAsync(context, next, currentEndpoint, options).ConfigureAwait(false);
            return;
        }

        var principal = ResolveCaller(context, options);
        if (principal is null) { WriteUnauthenticatedResponse(context); return; }

        if (GuestSurface.Is(principal) && currentEndpoint is not null && !IsGuestAllowed(currentEndpoint))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (GuestSurface.Is(principal)) { context.RequestServices.GetService<IBrainResidencyRegistry>()?.Touch(principal.Brain.Value); }

        using var entered = Edge(context).Enter(principal);
        if (context.User.Identity?.IsAuthenticated != true && currentEndpoint?.Metadata.GetMetadata<FrameworkSurface>() is not null)
        {
            context.User = SessionUser(principal);
        }

        await next(context).ConfigureAwait(false);
    }

    private static async Task PassAllowAnonymousAsync(HttpContext context, RequestDelegate next, Endpoint endpoint, AuthOptions options)
    {
        if (endpoint.Metadata.GetMetadata<Host.Http.OptionalSessionMetadata>() is not null
            && ResolveCaller(context, options) is { } optionalPrincipal
            && !GuestSurface.Is(optionalPrincipal))
        {
            using var optionalEntered = Edge(context).Enter(optionalPrincipal);
            await next(context).ConfigureAwait(false);
            return;
        }

        await next(context).ConfigureAwait(false);
    }

    private static void WriteUnauthenticatedResponse(HttpContext context)
    {
        if (IsNativeGrpcRequest(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/grpc";
            context.Response.Headers["grpc-status"] = "16";
            context.Response.Headers["grpc-message"] = "Unauthenticated.";
            return;
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
    }

    private static bool IsNativeGrpcRequest(HttpRequest request)
        => request.ContentType is { } ct
            && ct.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase)
            && !ct.StartsWith("application/grpc-web", StringComparison.OrdinalIgnoreCase);

    private static bool IsGuestAllowed(Endpoint endpoint)
        => endpoint.Metadata.GetMetadata<DigitalBrain.Runtime.Http.BrainRouteGroups.GuestClosed>() is null
            && (endpoint.Metadata.GetMetadata<GuestSurface.Door>() is not null
                || endpoint.Metadata.GetMetadata<DigitalBrain.Runtime.Http.BrainRouteGroups.GuestBrainDoor>() is not null);

    public static ClaimsPrincipal SessionUser(Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var person = caller.For ?? throw new UnauthorizedAccessException("Only a caller acting for a person has a session user.");
        return new(new ClaimsIdentity(
        [
            new Claim(SessionClaims.Principal, person.Principal),
            new Claim(SessionClaims.Account, person.Account),
            new Claim(SessionClaims.Brain, caller.Brain.Value),
        ], LocalSessionScheme));
    }

    public static Caller? ResolveCaller(HttpContext context, AuthOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);

        if (FromUser(context) is { } userCaller)
        {
            EdgeSession.Set(context, new EdgeSession(userCaller, ProofOf(context)));
            return userCaller;
        }

        var services = context.RequestServices;
        if (services?.GetService<EdgeAuthority>() is not null && services.GetService<CallerProofs>() is { } proofs)
        {
            if (proofs.Prove(context) is not { } proved) { return null; }
            EdgeSession.Set(context, proved);
            return proved.Caller;
        }

        var resolved = ResolvePrincipal(context, options.Posture, BasicCredential.FromOptions(options));
        if (resolved is not null) { EdgeSession.Set(context, new EdgeSession(resolved, CallerProofKinds.Declared)); }
        return resolved;
    }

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

    internal static string DefaultBrain(string accountId, string? claimBrain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        return claimBrain is { Length: > 0 } ? claimBrain : DefaultLogin;
    }

    internal static IdentityHostOptions IdentityOf(HttpContext context)
        => context.RequestServices?.GetService<IOptions<IdentityHostOptions>>()?.Value ?? DefaultIdentity;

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

    private static Caller? Build(string principalId, string accountId, HttpContext context, string? claimBrain = null)
    {
        var brainId = context.Request.RouteValues.TryGetValue("brainId", out var routeBrain)
            && routeBrain is string { Length: > 0 } brainValue
                ? brainValue
                : DefaultBrain(accountId, claimBrain);
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        if (!BrainId.IsValid(brainId)) { return null; }

        var edge = Edge(context);
        var brain = new BrainId(brainId);
        return GuestSurface.IsGuestPrincipal(principalId) ? edge.Guest(principalId, accountId, brain) : edge.Person(principalId, accountId, brain);
    }

    private static bool IsAnonymous(HttpRequest request, bool openRegistration)
    {
        if (HttpMethods.IsOptions(request.Method)) { return true; }
        var requested = request.Path.Value?.ToLowerInvariant();
        if (requested is "/identity/session" or "/identity/residency" or "/identity/logout" or PresenceProof.ExchangePath) { return true; }
        if (requested is "/identity/login" && IdentityOf(request.HttpContext).BuiltInPasswordEndpoints) { return true; }
        if (requested is "/identity/register" && openRegistration) { return true; }
        return AnonymousPaths.Any(path => request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase));
    }
}
