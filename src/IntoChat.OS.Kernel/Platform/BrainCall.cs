using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Errors;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using Grpc.Core;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans.Runtime;

namespace IntoChat.OS.Kernel.Platform;

internal static partial class BrainCall
{
    private static readonly string[] ForwardingHeaders = ["X-Forwarded-For", "Forwarded", "X-Original-For"];

    internal const string ErrorDomain = "ui.intochat-os.io";
    internal const string DomainTrailer = "error-domain";
    internal const string ReasonTrailer = "error-reason";
    internal const string CurrentRevisionTrailer = "current-revision";

    public static async Task<Caller> Enter(ServerCallContext context, string brainId)
    {
        if (!BrainScope.IsValidId(brainId))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "brain_id is not a valid brain id."));
        }

        var http = context.GetHttpContext();
        var asApp = ActingAs(http);
        var caller = ResolveEnterCaller(http, new BrainId(brainId), asApp);
        if (await BrainRouteGroups.Decide(http, brainId) is { } denied)
        {
            var code = denied is IStatusCodeHttpResult { StatusCode: StatusCodes.Status401Unauthorized }
                ? StatusCode.Unauthenticated
                : StatusCode.PermissionDenied;
            throw new RpcException(new Status(code, "This brain is not yours."));
        }

        return BrainRouteGroups.Stood(http, caller, brainId, presentEdgeApp: IsPresentEdgeApp(caller, asApp, http)) ?? caller;
    }

    private static Caller ResolveEnterCaller(HttpContext http, BrainId brain, string? asApp)
    {
        var edge = http.RequestServices.GetRequiredService<EdgeAuthority>();
        return HttpCaller.Current(http) switch
        {
            { Actor: Actor.Person person } current when asApp is not null => edge.App(asApp, person, brain, current.Conversation),
            { Actor: Actor.Person } current => edge.ActingIn(current, brain),
            { Actor: Actor.App { Key: GuestSurface.AppId } app } current => edge.Guest(app.For.Principal, app.For.Account, brain, current.Conversation),
            null => throw new RpcException(new Status(StatusCode.Unauthenticated, "The call carries no caller.")),
            _ => throw new RpcException(new Status(StatusCode.PermissionDenied, "Only a person's session reaches a brain over this channel.")),
        };
    }

    internal static bool IsPresentEdgeApp(Caller caller, string? asApp, HttpContext http)
        => asApp is not null && string.Equals(asApp, CallerApps.Cli, StringComparison.Ordinal)
            && caller.Actor is Actor.App { Key: CallerApps.Cli } && caller.Via is null && !caller.Inside
            && IsLocalSocket(http)
            && http.Request.Headers.Authorization.Count == 0;

    internal static bool IsLocalSocket(HttpContext http)
    {
        if (ForwardingHeaders.Any(http.Request.Headers.ContainsKey)) { return false; }
        if (http.Features.Get<IUnixPeerIdentityFeature>() is { IsUnixDomainSocket: true } uds)
        {
            return !OperatingSystem.IsLinux() || uds.Peer is not null;
        }

        return http.Connection.RemoteIpAddress is { } remote
            && System.Net.IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote);
    }

    private static string? ActingAs(HttpContext http)
    {
        if (!http.Request.Headers.TryGetValue(ActingApp.HeaderName, out var named)) { return null; }
        if (named.Count != 1 || !ActingApp.IsEdgeApp(named[0]))
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, $"{ActingApp.HeaderName} may only name an edge app of the OS."));
        }

        return named[0];
    }

    public static RpcException Translate(Exception error, ILogger? logger = null)
        => error switch
        {
            RevisionConflictException e => Refused(StatusCode.Aborted, e.Message, "REVISION_CONFLICT",
                (CurrentRevisionTrailer, e.CurrentRevision.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            StaleActionException e => Refused(StatusCode.FailedPrecondition, e.Message, "STALE_ACTION"),
            ClaimRequiredException e => Refused(StatusCode.FailedPrecondition, e.Message, e.Decision.Code,
                ("requires-claim", "true"), ("capability", e.Decision.Capability.ToString()), ("claim-endpoint", "/identity/claim")),
            BrainMemoryLimitExceededException e => Refused(StatusCode.ResourceExhausted, e.Message, "EPHEMERAL_MEMORY_LIMIT",
                ("requires-claim", "true"), ("claim-endpoint", "/identity/claim")),
            BrainUnavailableException or TimeoutException or OrleansException => TranslateUnavailable(error, logger),
            ArgumentException e => new RpcException(new Status(StatusCode.InvalidArgument, e.Message)),
            UnauthorizedAccessException e => new RpcException(new Status(StatusCode.PermissionDenied, e.Message)),
            KeyNotFoundException e => new RpcException(new Status(StatusCode.NotFound, e.Message)),
            TypeLoadException e => new RpcException(new Status(StatusCode.InvalidArgument, e.Message)),
            _ => TranslateUnexpected(error, logger),
        };

    private static RpcException TranslateUnavailable(Exception error, ILogger? logger)
    {
        logger?.LogWarning(error, "Neuron channel unavailable");
        return new RpcException(new Status(StatusCode.Unavailable, error.Message));
    }

    private static RpcException TranslateUnexpected(Exception error, ILogger? logger)
    {
        logger?.LogError(error, "Neuron channel call failed");
        return new RpcException(new Status(StatusCode.Internal, "The neuron channel failed; see the host's logs."));
    }

    private static RpcException Refused(StatusCode code, string message, string reason, params (string Key, string Value)[] details)
    {
        var trailers = new Metadata { { DomainTrailer, ErrorDomain }, { ReasonTrailer, reason } };
        foreach (var (key, value) in details) { trailers.Add(key, value); }
        return new RpcException(new Status(code, message), trailers, message);
    }
}
