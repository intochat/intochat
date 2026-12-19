using DigitalBrain.Access;
using DigitalBrain.Components;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Access;

internal sealed class OrleansCallerAmbient : ICallerCarrier
{
    internal const string Key = "db.access.caller";
    internal const string ClusterClientDelegate = "cluster-client";

    public static OrleansCallerAmbient Instance { get; } = new();
    public Caller? Current => RequestContext.Get(Key) is CallerWire wire ? Read(wire) : null;
    public bool IsKernelActive => InProcessCallerScope.IsActive && Current?.Actor is null or Actor.Kernel;

    public IDisposable Enter(Caller? caller)
    {
        var previous = RequestContext.Get(Key);
        Set(caller is null ? null : Write(caller));
        IDisposable? scope = caller?.Actor is Actor.Kernel or Actor.Module or Actor.Scheduler
            ? InProcessCallerScope.Enter()
            : caller is not null
                ? InProcessCallerScope.EnterEdge()
                : null;
        return new Restore(previous, scope);
    }

    public IDisposable EnterKernelScope(bool clearCaller)
    {
        var scope = InProcessCallerScope.Enter();
        if (!clearCaller) { return scope; }
        var previous = RequestContext.Get(Key);
        RequestContext.Remove(Key);
        return new ClearRestore(scope, previous);
    }

    internal static Caller? Read(CallerWire? wire)
    {
        if (wire is null) { return null; }
        var brain = BrainId.TryParseUserOrSystem(wire.Brain, out var parsed) ? parsed : new BrainId(wire.Brain);
        var actor = ReadActor(wire);
        NeuronId? via = string.IsNullOrEmpty(wire.Via) ? null : NeuronId.Parse(wire.Via);
        ComponentId? component = string.IsNullOrEmpty(wire.Component) ? null : new ComponentId(wire.Component);
        var standing = Enum.IsDefined(typeof(Standing), (int)wire.Standing) ? (Standing)wire.Standing : Standing.None;
        return new Caller(actor, brain, wire.Conversation, via, wire.Inside, component, standing: standing, agency: ReadAgency(wire));
    }

    private static Actor ReadActor(CallerWire wire) => wire.Actor switch
    {
        0 => new Actor.Person(wire.Principal ?? string.Empty, wire.Account ?? string.Empty),
        1 => new Actor.Agent(new Actor.Person(wire.Principal ?? string.Empty, wire.Account ?? string.Empty)),
        2 => new Actor.App(wire.Name ?? string.Empty, new Actor.Person(wire.Principal ?? string.Empty, wire.Account ?? string.Empty)),
        3 => new Actor.Module(wire.Name ?? string.Empty),
        4 => new Actor.Scheduler(),
        5 => new Actor.Kernel(),
        _ => new Actor.Person(wire.Principal ?? string.Empty, wire.Account ?? string.Empty),
    };

    private static Agency? ReadAgency(CallerWire wire) => wire.Agency switch
    {
        CallerWire.AgencyDirect => new Agency.Direct(),
        CallerWire.AgencyOwnerSurface when !string.IsNullOrEmpty(wire.AgencyName) => new Agency.OwnerSurface(wire.AgencyName),
        CallerWire.AgencyDelegated when !string.IsNullOrEmpty(wire.AgencyName) => new Agency.Delegated(wire.AgencyName, wire.AgencyOwnerPresentOrigin, wire.AgencyActs ?? []),
        CallerWire.AgencyApp when !string.IsNullOrEmpty(wire.AgencyName) => new Agency.App(wire.AgencyName),
        CallerWire.AgencyPlatform => new Agency.Platform(),
        _ => null,
    };

    internal static void ForgetAuthority(CallerWire wire)
    {
        ArgumentNullException.ThrowIfNull(wire);
        wire.Standing = (byte)Standing.None;
        var person = wire.Actor == CallerWire.ActorPerson;
        wire.Agency = person ? CallerWire.AgencyDelegated : null;
        wire.AgencyName = person ? ClusterClientDelegate : null;
        wire.AgencyOwnerPresentOrigin = false;
        wire.AgencyActs = null;
    }

    internal static void DelegateTo(CallerWire wire, string @delegate)
    {
        ArgumentNullException.ThrowIfNull(wire);
        wire.Agency = CallerWire.AgencyDelegated;
        wire.AgencyName = @delegate;
        wire.AgencyOwnerPresentOrigin = false;
        wire.AgencyActs = null;
    }

    internal static CallerWire Write(Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var wire = new CallerWire
        {
            Brain = caller.Brain.Value,
            Conversation = caller.Conversation,
            Via = caller.Via?.ToString(),
            Inside = caller.Inside,
            Component = caller.Component?.Value,
            Standing = (byte)caller.Standing,
        };
        WriteAgency(wire, caller.Agency);
        WriteActor(wire, caller.Actor);
        return wire;
    }

    private static void WriteAgency(CallerWire wire, Agency? agency)
    {
        switch (agency)
        {
            case Agency.Direct: wire.Agency = CallerWire.AgencyDirect; break;
            case Agency.OwnerSurface surface: wire.Agency = CallerWire.AgencyOwnerSurface; wire.AgencyName = surface.Surface; break;
            case Agency.Delegated delegated:
                wire.Agency = CallerWire.AgencyDelegated;
                wire.AgencyName = delegated.Delegate;
                wire.AgencyOwnerPresentOrigin = delegated.OwnerPresentOrigin;
                wire.AgencyActs = delegated.Acts.Count == 0 ? null : [.. delegated.Acts];
                break;
            case Agency.App app: wire.Agency = CallerWire.AgencyApp; wire.AgencyName = app.Key; break;
            case Agency.Platform: wire.Agency = CallerWire.AgencyPlatform; break;
        }
    }

    private static void WriteActor(CallerWire wire, Actor actor)
    {
        switch (actor)
        {
            case Actor.Person person: wire.Actor = 0; wire.Principal = person.Principal; wire.Account = person.Account; break;
            case Actor.Agent agent: wire.Actor = 1; wire.Principal = agent.For.Principal; wire.Account = agent.For.Account; break;
            case Actor.App app: wire.Actor = 2; wire.Name = app.Key; wire.Principal = app.For.Principal; wire.Account = app.For.Account; break;
            case Actor.Module module: wire.Actor = 3; wire.Name = module.Id; break;
            case Actor.Scheduler: wire.Actor = 4; break;
            case Actor.Kernel: wire.Actor = 5; break;
            default: wire.Actor = 255; break;
        }
    }

    private static void Set(CallerWire? wire)
    {
        if (wire is null) { RequestContext.Remove(Key); }
        else { RequestContext.Set(Key, wire); }
    }

    private sealed class Restore(object? previous, IDisposable? scope) : IDisposable
    {
        public void Dispose()
        {
            scope?.Dispose();
            if (previous is null) { RequestContext.Remove(Key); }
            else { RequestContext.Set(Key, previous); }
        }
    }

    private sealed class ClearRestore(IDisposable scope, object? previous) : IDisposable
    {
        public void Dispose()
        {
            if (previous is null) { RequestContext.Remove(Key); }
            else { RequestContext.Set(Key, previous); }
            scope.Dispose();
        }
    }
}
