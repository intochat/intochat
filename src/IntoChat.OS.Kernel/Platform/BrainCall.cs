using System.Collections.Concurrent;
using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Errors;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Capabilities;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using IntoChat.OS.Modules.Identity.Contracts.Integrations;

namespace IntoChat.OS.Kernel.Platform;

// A gRPC message carries its brain where an HTTP route carries it in the path: the same id rule,
// the same membership decision, then the brain stamped into the caller for BrainScope.CurrentId().
internal static class BrainCall
{
    private static readonly ConcurrentDictionary<Type, BrainCapability?> CapabilityCache = new();
    private static readonly ConcurrentDictionary<Type, bool> GuestDeniedCache = new();

    // The edge's caller again, in the brain the message names, once the membership decision admitted it. The caller enters it:
    // an ambient entered in an async helper does not flow back.
    public static async Task<Caller> Enter(ServerCallContext context, string brainId)
    {
        if (!BrainScope.IsValidId(brainId)) { throw new RpcException(new Status(StatusCode.InvalidArgument, "brain_id is not a valid brain id.")); }
        var http = context.GetHttpContext();
        var edge = http.RequestServices.GetRequiredService<EdgeAuthority>();
        var brain = new BrainId(brainId);
        var asApp = ActingAs(http);
        var caller = HttpCaller.Current(http) switch
        {
            { Actor: Actor.Person person } current when asApp is not null => edge.App(asApp, person, brain, current.Conversation),
            // The same caller moved into the message's brain, never re-minted: a relayed, delegated or remote person stays what it was.
            { Actor: Actor.Person } current => edge.ActingIn(current, brain),
            { Actor: Actor.App { Key: GuestSurface.AppId } app } current => edge.Guest(app.For.Principal, app.For.Account, brain, current.Conversation),
            null => throw new RpcException(new Status(StatusCode.Unauthenticated, "The call carries no caller.")),
            _ => throw new RpcException(new Status(StatusCode.PermissionDenied, "Only a person's session reaches a brain over this channel.")),
        };
        if (await BrainRouteGroups.Decide(http, brainId) is { } denied)
        {
            var code = denied is IStatusCodeHttpResult { StatusCode: StatusCodes.Status401Unauthorized } ? StatusCode.Unauthenticated : StatusCode.PermissionDenied;
            throw new RpcException(new Status(code, "This brain is not yours."));
        }
        // Standing is proven here, from the membership Decide just read, never from the message. Only the shipped cli, on this machine,
        // acting for a person whose live session this request proved, is an edge app the owner is present on (owner decision (b),
        // 30 Nov 2026; Security & QA: loopback and never Basic).
        return BrainRouteGroups.Stood(http, caller, brainId, presentEdgeApp: IsPresentEdgeApp(caller, asApp, http)) ?? caller;
    }

    // Enforces IBrainCapabilityPolicy on gRPC neuron calls so unauthenticated Day-0 ephemeral sessions cannot bypass
    // HTTP capability gates by invoking connector, background automation, device enrollment, or secret neurons directly.
    internal static async Task EnforceCapabilityAsync(
        IServiceProvider services,
        Caller caller,
        string brainId,
        string? contract,
        string? key,
        NeuronSurface? surface,
        CancellationToken ct)
    {
        var isGuest = GuestSurface.Is(caller);
        var isEphemeral = services.GetService<IBrainResidencyRegistry>()?.TryGetEphemeral(brainId, out _) == true;
        if (!isGuest && !isEphemeral)
        {
            return;
        }

        var resolved = surface is not null
            ? await surface.TryResolveContract(contract ?? string.Empty, ct).ConfigureAwait(false)
            : TryResolveContractFromLoadedAssemblies(contract);

        if (isGuest && IsAdminContract(resolved, contract))
        {
            throw new UnauthorizedAccessException("An ephemeral guest session cannot access administrative identity neurons.");
        }

        var match = ClassifyCapability(key, resolved, contract);
        if (match is null)
        {
            return;
        }

        var policy = services.GetService<IBrainCapabilityPolicy>();
        if (policy is not null)
        {
            var decision = await policy.EvaluateAsync(brainId, match.Value.Capability, match.Value.Resource, ct).ConfigureAwait(false);
            if (!decision.Allowed)
            {
                throw new ClaimRequiredException(decision);
            }
        }
        else if (isGuest || isEphemeral)
        {
            throw new ClaimRequiredException(CapabilityDecision.RequireClaim(
                match.Value.Capability,
                "Sign in to claim your workspace to unlock this capability.",
                match.Value.Resource));
        }
    }

    internal static (BrainCapability Capability, string? Resource)? ClassifyCapability(
        string? key,
        Type? resolvedContract,
        string? contractName = null)
    {
        var keyText = key?.Trim() ?? string.Empty;
        if (ConnectionKeys.TryParse(keyText, out var parsedConn))
        {
            return (BrainCapability.ExternalConnector, parsedConn.ConnectorId);
        }

        if (resolvedContract is null)
        {
            return ClassifyByNameFallback(contractName, keyText);
        }

        var capability = CapabilityCache.GetOrAdd(resolvedContract, static t =>
            t.GetCustomAttribute<RequiresCapabilityAttribute>(inherit: true)?.Capability
            ?? t.Assembly.GetCustomAttribute<RequiresCapabilityAttribute>()?.Capability
            ?? (typeof(IConnection).IsAssignableFrom(t)
                || typeof(IConnectionInbound).IsAssignableFrom(t)
                || typeof(IConnectionCatalog).IsAssignableFrom(t)
                || typeof(IConnectionRequests).IsAssignableFrom(t)
                || typeof(IIntegration).IsAssignableFrom(t)
                ? BrainCapability.ExternalConnector
                : null));

        return capability is { } cap ? (cap, resolvedContract.Name) : ClassifyByNameFallback(contractName ?? resolvedContract.FullName, keyText);
    }

    private static (BrainCapability Capability, string? Resource)? ClassifyByNameFallback(string? contractName, string keyText)
    {
        var text = contractName?.Trim() ?? string.Empty;
        if (text.Length == 0 && keyText.Length == 0) { return null; }
        var shortName = text.Contains('.', StringComparison.Ordinal) ? text[(text.LastIndexOf('.') + 1)..] : text;

        if (shortName is "IOsVault" or "IVault" or "ISecretVault"
            || text.Contains(".Secrets.", StringComparison.OrdinalIgnoreCase)
            || keyText.EndsWith("/vault", StringComparison.OrdinalIgnoreCase))
        {
            return (BrainCapability.DurableSecrets, shortName.Length > 0 ? shortName : "vault");
        }

        if (shortName is "IReminder" or "ITimer"
            || text.Contains(".Time.", StringComparison.OrdinalIgnoreCase))
        {
            return (BrainCapability.BackgroundAutomation, shortName);
        }

        if (shortName is "IDeviceEnrollment" or "IDeviceLink"
            || text.Contains(".Devices.", StringComparison.OrdinalIgnoreCase))
        {
            return (BrainCapability.DeviceEnrollment, shortName);
        }

        if (shortName is "IConnection" or "IRepository" or "ILinearIssue" or "IIntegration")
        {
            return (BrainCapability.ExternalConnector, shortName);
        }

        return null;
    }

    internal static bool IsAdminContract(Type? resolvedContract, string? contractName = null)
        => (resolvedContract is not null
            && GuestDeniedCache.GetOrAdd(resolvedContract, static t =>
                t.IsDefined(typeof(InternalAttribute), inherit: false)
                || t.IsDefined(typeof(GuestDeniedAttribute), inherit: true)))
            || (contractName?.Trim() is { Length: > 0 } name
                && (string.Equals(name, "IDirectory", StringComparison.Ordinal)
                    || name.EndsWith(".IDirectory", StringComparison.Ordinal)));

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Neuron contract interfaces are preserved by AotPreservationGenerator across all contract assemblies.")]
    private static Type? TryResolveContractFromLoadedAssemblies(string? contract)
    {
        if (string.IsNullOrWhiteSpace(contract))
        {
            return null;
        }

        var trimmed = contract.Trim();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic) { continue; }
            if (assembly.GetType(trimmed, throwOnError: false, ignoreCase: false) is { IsInterface: true } exact)
            {
                return exact;
            }
        }

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic) { continue; }
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex)
            {
                types = [.. ex.Types.Where(static t => t is not null).Cast<Type>()];
            }
            foreach (var type in types)
            {
                if (type.IsInterface && string.Equals(type.Name, trimmed, StringComparison.Ordinal))
                {
                    return type;
                }
            }
        }

        return null;
    }

    // Only the exact shipped cli key, minted from the person's own session on this request (BrainCall.Enter's first arm), from this
    // machine, and proven by the presence token or the cli's saved session cookie (owner decision N5: an accepted risk). This machine
    // means the socket's own address is loopback (an IPv4-mapped one too) and no proxy forwarded the request: a forwarded address is
    // never trusted, even from a known network. Any Authorization header (Basic, a Bearer token) is not presence.
    internal static bool IsPresentEdgeApp(Caller caller, string? asApp, HttpContext http)
        => asApp is not null && string.Equals(asApp, CallerApps.Cli, StringComparison.Ordinal)
            && caller.Actor is Actor.App { Key: CallerApps.Cli } && caller.Via is null && !caller.Inside
            && IsLocalSocket(http)
            && http.Request.Headers.Authorization.Count == 0;

    private static readonly string[] ForwardingHeaders = ["X-Forwarded-For", "Forwarded", "X-Original-For"];

    internal static bool IsLocalSocket(HttpContext http)
    {
        if (ForwardingHeaders.Any(http.Request.Headers.ContainsKey)) { return false; }
        if (http.Features.Get<IUnixPeerIdentityFeature>() is { IsUnixDomainSocket: true } uds)
        {
            return !OperatingSystem.IsLinux() || uds.Peer is not null;
        }
        if (http.Connection.RemoteIpAddress is not { } remote) { return false; }
        return System.Net.IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote);
    }

    // The edge app a proven person asked to act as (ActingApp), or null. A header naming anything else is refused rather than
    // ignored, so a caller never runs with more authority than it asked for.
    private static string? ActingAs(HttpContext http)
    {
        if (!http.Request.Headers.TryGetValue(ActingApp.HeaderName, out var named)) { return null; }
        if (named.Count != 1 || !ActingApp.IsEdgeApp(named[0]))
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, $"{ActingApp.HeaderName} may only name an edge app of the OS."));
        }
        return named[0];
    }

    // Error details ride in trailers until the status-details packages arrive with protocol v1 (W2 PR 5a):
    // the domain, a reason from the closed list, and per-reason metadata.
    internal const string ErrorDomain = "ui.intochat-os.io";
    internal const string DomainTrailer = "error-domain";
    internal const string ReasonTrailer = "error-reason";
    internal const string CurrentRevisionTrailer = "current-revision";

    // A caller's own mistakes come back with their reason; the host's failures stay in its logs.
    public static RpcException Translate(Exception error, ILogger? logger = null)
    {
        switch (error)
        {
            // Before ArgumentException and the default: both conflicts are the caller's to resolve, not host failures.
            case RevisionConflictException e:
                return Refused(StatusCode.Aborted, e.Message, "REVISION_CONFLICT", (CurrentRevisionTrailer, e.CurrentRevision.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            case StaleActionException e: return Refused(StatusCode.FailedPrecondition, e.Message, "STALE_ACTION");
            case ClaimRequiredException e:
                return Refused(
                    StatusCode.FailedPrecondition,
                    e.Message,
                    e.Decision.Code,
                    ("requires-claim", "true"),
                    ("capability", e.Decision.Capability.ToString()),
                    ("claim-endpoint", "/identity/claim"));
            case BrainMemoryLimitExceededException e:
                return Refused(StatusCode.ResourceExhausted, e.Message, "EPHEMERAL_MEMORY_LIMIT", ("requires-claim", "true"), ("claim-endpoint", "/identity/claim"));
            case ArgumentException e: return new RpcException(new Status(StatusCode.InvalidArgument, e.Message));
            case UnauthorizedAccessException e: return new RpcException(new Status(StatusCode.PermissionDenied, e.Message));
            case KeyNotFoundException e: return new RpcException(new Status(StatusCode.NotFound, e.Message));
            case TypeLoadException e: return new RpcException(new Status(StatusCode.InvalidArgument, e.Message));
            default:
                logger?.LogError(error, "Neuron channel call failed");
                return new RpcException(new Status(StatusCode.Internal, "The neuron channel failed; see the host's logs."));
        }
    }

    private static RpcException Refused(StatusCode code, string message, string reason, params (string Key, string Value)[] details)
    {
        var trailers = new Metadata { { DomainTrailer, ErrorDomain }, { ReasonTrailer, reason } };
        foreach (var (key, value) in details) { trailers.Add(key, value); }
        return new RpcException(new Status(code, message), trailers, message);
    }
}
