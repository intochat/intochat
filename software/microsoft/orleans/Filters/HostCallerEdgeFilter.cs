using IntoChat.Sdk.Identity.Access;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
namespace Microsoft.Software.Orleans.Filters;

internal static class HostSiloOrigin
{
    private const string RequestContextKey = "db.internal.silo_origin";
    private static string s_siloSecretToken = Guid.NewGuid().ToString("N");

    public static void ConfigureClusterSecret(string? secret)
    {
        if (!string.IsNullOrWhiteSpace(secret))
        {
            s_siloSecretToken = secret.Trim();
        }
    }

    public static bool IsCurrent => string.Equals(RequestContext.Get(RequestContextKey) as string, s_siloSecretToken, StringComparison.Ordinal);

    public static void Stamp() => RequestContext.Set(RequestContextKey, s_siloSecretToken);
}

internal sealed class HostCallerEdgeFilter : IIncomingGrainCallFilter, IOutgoingGrainCallFilter
{
    public async Task Invoke(IOutgoingGrainCallContext context)
    {
        HostSiloOrigin.Stamp();
        await context.Invoke();
    }

    public async Task Invoke(IIncomingGrainCallContext context)
    {
        if (RequestContext.Get(OrleansCallerAmbient.Key) is HostCallerWire wire)
        {
            var copy = wire.Clone();
            ValidateCallerWire(context, copy);
            RequestContext.Set(OrleansCallerAmbient.Key, copy);
        }

        await context.Invoke();
    }

    private static void ValidateCallerWire(IIncomingGrainCallContext context, HostCallerWire wire)
    {
        var isInternalGrain = HostSiloOrigin.IsCurrent
            && context.SourceId is { } source
            && !source.IsDefault
            && !SystemTargetGrainId.TryParse(source, out _)
            && source.Type.ToString() is { Length: > 0 } sourceType
            && !sourceType.StartsWith("sys.", StringComparison.OrdinalIgnoreCase)
            && !sourceType.StartsWith("orleans.", StringComparison.OrdinalIgnoreCase)
            && !sourceType.Contains("Silo", StringComparison.OrdinalIgnoreCase)
            && !sourceType.Contains("Client", StringComparison.OrdinalIgnoreCase);
        var isKernelScope = HostInProcessCallerScope.IsActive;
        var isInternal = isInternalGrain || isKernelScope;
        var isEdgeVerified = isInternal || HostInProcessCallerScope.IsEdgeActive;

        if (!isEdgeVerified)
        {
            wire.Inside = false;
            wire.Via = null;
            wire.Component = null;
            OrleansCallerAmbient.ForgetAuthority(wire);
            RequireExternalActor(wire, "from external callers");
        }
        else if (!isInternal)
        {
            wire.Component = null;
            RequireExternalActor(wire, "without kernel scope");
        }
        else
        {
            if (isInternalGrain || wire.Actor is HostCallerWire.ActorKernel or HostCallerWire.ActorScheduler or HostCallerWire.ActorModule)
            {
                wire.Inside = true;
            }
            if (isInternalGrain && context.SourceId is { } sender && !SentByVia(wire, sender))
            {
                OrleansCallerAmbient.DelegateTo(wire, NeuronTypeOf(sender));
            }
        }
    }

    private static void RequireExternalActor(HostCallerWire wire, string suffix)
    {
        if (wire.Actor is not (HostCallerWire.ActorPerson or HostCallerWire.ActorAgent or HostCallerWire.ActorApp))
        {
            throw new UnauthorizedAccessException(
                $"External client cannot claim actor kind {wire.Actor}. Only Person, Agent, and App are permitted {suffix}.");
        }
    }

    private static bool SentByVia(HostCallerWire wire, GrainId sender)
        => wire.Agency is not (HostCallerWire.AgencyDirect or HostCallerWire.AgencyOwnerSurface)
            || (wire.Via is { Length: > 0 } via && string.Equals(sender.Key.ToString(), via, StringComparison.Ordinal));

    private static string NeuronTypeOf(GrainId sender)
    {
        var parts = sender.Key.ToString()?.Split('/') ?? [];
        return parts.Length >= 3 && parts[1].Length > 0 ? parts[1] : "inside";
    }
}
