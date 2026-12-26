using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software;

namespace IntoChat.Sdk.Identity.Access;

public sealed class OrleansCallerAmbient : ICallerCarrier
{
    public const string Key = "db.access.caller";

    public static OrleansCallerAmbient Instance { get; } = new();

    public static string CurrentBrainId()
        => Instance.Current?.Brain.Value ?? throw new InvalidOperationException("No caller context is stamped on this call.");

    public static void RequireNotAppCaller(string message)
    {
        var caller = Instance.Current ?? throw new UnauthorizedAccessException("No caller context was stamped at a trusted edge.");
        if (caller.Actor is Actor.App) { throw new UnauthorizedAccessException(message); }
    }

    public static void RequireBrainMember(string brainId, string message)
    {
        var caller = Instance.Current ?? throw new UnauthorizedAccessException("No caller context was stamped at a trusted edge.");
        if (caller.Actor is Actor.App || caller.Brain.Value != brainId) { throw new UnauthorizedAccessException(message); }
    }

    public Caller? Current => HostAmbientContext.Store.Get(Key) is HostCallerWire wire ? Read(wire) : null;

    public bool IsKernelActive => HostInProcessCallerScope.IsActive && Current?.Actor is null or Actor.Kernel;

    public IDisposable Enter(Caller? caller)
    {
        var previous = HostAmbientContext.Store.Get(Key);
        Set(caller is null ? null : Write(caller));
        IDisposable? scope = caller?.Actor is Actor.Kernel or Actor.Module or Actor.Scheduler
            ? HostInProcessCallerScope.Enter()
            : caller is not null
                ? HostInProcessCallerScope.EnterEdge()
                : null;
        return new Restore(previous, scope);
    }

    public IDisposable EnterKernelScope(bool clearCaller)
    {
        var scope = HostInProcessCallerScope.Enter();
        if (!clearCaller) { return scope; }
        var previous = HostAmbientContext.Store.Get(Key);
        HostAmbientContext.Store.Remove(Key);
        return new ClearRestore(scope, previous);
    }

    public static Caller? Read(HostCallerWire? wire)
        => wire is null ? null : Read(wire, wire.RemoteVerified);

    public static Caller? Read(HostCallerWire? wire, bool remoteVerified)
    {
        if (wire is null) { return null; }
        var brain = BrainId.TryParse(wire.Brain, out var parsed) ? parsed : new BrainId(wire.Brain);
        var actor = ReadActor(wire);
        NeuronId? via = string.IsNullOrEmpty(wire.Via) ? null : NeuronId.Parse(wire.Via);
        SoftwareId? software = !string.IsNullOrEmpty(wire.Component) && TryParseSoftwareId(wire.Component, out var sw) ? sw : null;
        var standing = Enum.IsDefined(typeof(Standing), (int)wire.Standing) ? (Standing)wire.Standing : Standing.None;
        return new Caller(actor, brain, wire.Conversation, via, wire.Inside, software, wire.RemoteVerified || remoteVerified, standing, ReadAgency(wire));
    }

    private static bool TryParseSoftwareId(string value, out SoftwareId id)
    {
        if (value.Contains('/', StringComparison.Ordinal))
        {
            var parts = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2) { id = new SoftwareId(parts[0], parts[1]); return true; }
        }
        if (value.StartsWith("app.", StringComparison.Ordinal) && value.Length > 4)
        {
            id = new SoftwareId("intochat", value["app.".Length..]);
            return true;
        }
        id = default;
        return false;
    }

    private static Actor ReadActor(HostCallerWire wire) => wire.Actor switch
    {
        0 => new Actor.Person(wire.Principal ?? string.Empty, wire.Account ?? string.Empty),
        1 => new Actor.Agent(new Actor.Person(wire.Principal ?? string.Empty, wire.Account ?? string.Empty)),
        2 => new Actor.App(wire.Name ?? string.Empty, new Actor.Person(wire.Principal ?? string.Empty, wire.Account ?? string.Empty)),
        3 => new Actor.Module(wire.Name ?? string.Empty),
        4 => new Actor.Scheduler(),
        5 => new Actor.Kernel(),
        _ => new Actor.Person(wire.Principal ?? string.Empty, wire.Account ?? string.Empty),
    };

    private static Agency? ReadAgency(HostCallerWire wire) => wire.Agency switch
    {
        HostCallerWire.AgencyDirect => new Agency.Direct(),
        HostCallerWire.AgencyOwnerSurface when !string.IsNullOrEmpty(wire.AgencyName) => new Agency.OwnerSurface(wire.AgencyName),
        HostCallerWire.AgencyDelegated when !string.IsNullOrEmpty(wire.AgencyName) => new Agency.Delegated(wire.AgencyName, wire.AgencyOwnerPresentOrigin),
        HostCallerWire.AgencyApp when !string.IsNullOrEmpty(wire.AgencyName) => new Agency.App(wire.AgencyName),
        HostCallerWire.AgencyPlatform => new Agency.Platform(),
        _ => null,
    };

    public static void ForgetAuthority(HostCallerWire wire)
    {
        ArgumentNullException.ThrowIfNull(wire);
        wire.Standing = (byte)Standing.None;
        var person = wire.Actor == HostCallerWire.ActorPerson;
        wire.Agency = person ? HostCallerWire.AgencyDelegated : null;
        wire.AgencyName = person ? "cluster-client" : null;
        wire.AgencyOwnerPresentOrigin = false;
        wire.RemoteVerified = false;
    }

    public static void DelegateTo(HostCallerWire wire, string @delegate)
    {
        ArgumentNullException.ThrowIfNull(wire);
        wire.Agency = HostCallerWire.AgencyDelegated;
        wire.AgencyName = @delegate;
        wire.AgencyOwnerPresentOrigin = false;
    }

    public static HostCallerWire Write(Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var wire = new HostCallerWire
        {
            Brain = caller.Brain.Value,
            Conversation = caller.Conversation,
            Via = caller.Via?.ToString(),
            Inside = caller.Inside,
            Component = caller.Software?.FullName,
            Standing = (byte)caller.Standing,
            RemoteVerified = caller.RemoteVerified,
        };
        WriteAgency(wire, caller.Agency);
        WriteActor(wire, caller.Actor);
        return wire;
    }

    private static void WriteAgency(HostCallerWire wire, Agency? agency)
    {
        switch (agency)
        {
            case Agency.Direct: wire.Agency = HostCallerWire.AgencyDirect; break;
            case Agency.OwnerSurface surface: wire.Agency = HostCallerWire.AgencyOwnerSurface; wire.AgencyName = surface.Surface; break;
            case Agency.Delegated delegated:
                wire.Agency = HostCallerWire.AgencyDelegated;
                wire.AgencyName = delegated.Delegate;
                wire.AgencyOwnerPresentOrigin = delegated.OwnerPresentOrigin;
                break;
            case Agency.App app: wire.Agency = HostCallerWire.AgencyApp; wire.AgencyName = app.Key; break;
            case Agency.Platform: wire.Agency = HostCallerWire.AgencyPlatform; break;
        }
    }

    private static void WriteActor(HostCallerWire wire, Actor actor)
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

    private static void Set(HostCallerWire? wire)
    {
        if (wire is null) { HostAmbientContext.Store.Remove(Key); }
        else { HostAmbientContext.Store.Set(Key, wire); }
    }

    private sealed class Restore(object? previous, IDisposable? scope) : IDisposable
    {
        public void Dispose()
        {
            scope?.Dispose();
            if (previous is null) { HostAmbientContext.Store.Remove(Key); }
            else { HostAmbientContext.Store.Set(Key, previous); }
        }
    }

    private sealed class ClearRestore(IDisposable scope, object? previous) : IDisposable
    {
        public void Dispose()
        {
            if (previous is null) { HostAmbientContext.Store.Remove(Key); }
            else { HostAmbientContext.Store.Set(Key, previous); }
            scope.Dispose();
        }
    }
}
