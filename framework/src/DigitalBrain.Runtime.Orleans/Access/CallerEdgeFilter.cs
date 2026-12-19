using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Access;

internal sealed class CallerEdgeFilter : IIncomingGrainCallFilter
{
    public async Task Invoke(IIncomingGrainCallContext context)
    {
        if (RequestContext.Get(OrleansCallerAmbient.Key) is CallerWire wire)
        {
            ValidateCallerWire(context, wire);
        }

        await context.Invoke();
    }

    private static void ValidateCallerWire(IIncomingGrainCallContext context, CallerWire wire)
    {
        var isInternalGrain = SiloOrigin.IsCurrent && context.SourceId is { } source
            && !source.Type.ToString()!.StartsWith("sys.client", StringComparison.OrdinalIgnoreCase);
        var isInternal = isInternalGrain || InProcessCallerScope.IsActive;
        var isEdgeVerified = isInternal || InProcessCallerScope.IsEdgeActive;

        if (!isEdgeVerified)
        {
            ResetExternalWire(wire);
            RequireExternalActor(wire, "from external callers");
        }
        else if (!isInternal)
        {
            wire.Component = null;
            RequireExternalActor(wire, "without kernel scope");
        }
        else
        {
            ApplyInternalWire(context, wire, isInternalGrain);
        }
    }

    private static void ResetExternalWire(CallerWire wire)
    {
        wire.Inside = false;
        wire.Via = null;
        wire.Component = null;
        OrleansCallerAmbient.ForgetAuthority(wire);
    }

    private static void RequireExternalActor(CallerWire wire, string suffix)
    {
        if (wire.Actor is not (CallerWire.ActorPerson or CallerWire.ActorAgent or CallerWire.ActorApp))
        {
            throw new UnauthorizedAccessException(
                $"External client cannot claim actor kind {wire.Actor}. Only Person ({CallerWire.ActorPerson}), Agent ({CallerWire.ActorAgent}), and App ({CallerWire.ActorApp}) are permitted {suffix}.");
        }
    }

    private static void ApplyInternalWire(IIncomingGrainCallContext context, CallerWire wire, bool isInternalGrain)
    {
        if (isInternalGrain || wire.Actor is CallerWire.ActorKernel or CallerWire.ActorScheduler or CallerWire.ActorModule)
        {
            wire.Inside = true;
        }
        if (isInternalGrain && context.SourceId is { } sender && !SentByVia(wire, sender))
        {
            OrleansCallerAmbient.DelegateTo(wire, NeuronTypeOf(sender));
        }
    }

    private static bool SentByVia(CallerWire wire, GrainId sender)
        => wire.Agency is not (CallerWire.AgencyDirect or CallerWire.AgencyOwnerSurface)
            || (wire.Via is { Length: > 0 } via && string.Equals(sender.Key.ToString(), via, StringComparison.Ordinal));

    private static string NeuronTypeOf(GrainId sender)
    {
        var parts = sender.Key.ToString()?.Split('/') ?? [];
        return parts.Length >= 3 && parts[1].Length > 0 ? parts[1] : "inside";
    }
}
