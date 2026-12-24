using IntoChat.Access;
using IntoChat.Software;

namespace IntoChat.Host.Runtime;

public interface IHostNeuronTypeResolver
{
    Type? ResolveClass(string contractOrType);
}

public interface IAmbientContextStore
{
    object? Get(string key);
    void Set(string key, object? value);
    void Remove(string key);
}

public static class HostAmbientContext
{
    public static IAmbientContextStore Store { get; set; } = AsyncLocalAmbientContextStore.Instance;

    private sealed class AsyncLocalAmbientContextStore : IAmbientContextStore
    {
        public static readonly AsyncLocalAmbientContextStore Instance = new();
        private static readonly AsyncLocal<System.Collections.Immutable.ImmutableDictionary<string, object?>?> Values = new();

        public object? Get(string key)
            => Values.Value is { } dict && dict.TryGetValue(key, out var value) ? value : null;

        public void Set(string key, object? value)
            => Values.Value = (Values.Value ?? System.Collections.Immutable.ImmutableDictionary<string, object?>.Empty).SetItem(key, value);

        public void Remove(string key)
        {
            if (Values.Value is { } dict && dict.ContainsKey(key))
            {
                Values.Value = dict.Remove(key);
            }
        }
    }
}

public sealed class HostCallerWire
{
    public const byte ActorPerson = 0;
    public const byte ActorAgent = 1;
    public const byte ActorApp = 2;
    public const byte ActorModule = 3;
    public const byte ActorScheduler = 4;
    public const byte ActorKernel = 5;

    public byte Actor;
    public string? Principal;
    public string? Account;
    public string? Name;
    public string Brain = string.Empty;
    public string? Conversation;
    public string? Via;
    public bool Inside;
    public string? Component;

    public const byte AgencyDirect = 0;
    public const byte AgencyOwnerSurface = 1;
    public const byte AgencyDelegated = 2;
    public const byte AgencyApp = 3;
    public const byte AgencyPlatform = 4;

    public byte Standing;
    public byte? Agency;
    public string? AgencyName;
    public bool AgencyOwnerPresentOrigin;
    public string[]? AgencyActs;
    public bool RemoteVerified;

    public HostCallerWire Clone() => (HostCallerWire)MemberwiseClone();
}

public static class HostInProcessCallerScope
{
    private const string RequestContextKey = "db.internal.inprocess_scope";
    private const string EdgeRequestContextKey = "db.internal.edge_scope";
    private static readonly string ProcessSecretToken = Guid.NewGuid().ToString("N");
    private static readonly string EdgeSecretToken = Guid.NewGuid().ToString("N");
    private static readonly AsyncLocal<bool> LocalActive = new();
    private static readonly AsyncLocal<bool> LocalEdgeActive = new();

    public static bool IsActive => string.Equals(HostAmbientContext.Store.Get(RequestContextKey) as string, ProcessSecretToken, StringComparison.Ordinal);

    public static bool IsEdgeActive => IsActive
        || string.Equals(HostAmbientContext.Store.Get(EdgeRequestContextKey) as string, EdgeSecretToken, StringComparison.Ordinal);

    public static IDisposable Enter()
    {
        var prior = HostAmbientContext.Store.Get(RequestContextKey);
        var priorLocal = LocalActive.Value;
        HostAmbientContext.Store.Set(RequestContextKey, ProcessSecretToken);
        LocalActive.Value = true;
        return new Scope(RequestContextKey, prior, LocalActive, priorLocal);
    }

    public static IDisposable EnterEdge()
    {
        var prior = HostAmbientContext.Store.Get(EdgeRequestContextKey);
        var priorLocal = LocalEdgeActive.Value;
        HostAmbientContext.Store.Set(EdgeRequestContextKey, EdgeSecretToken);
        LocalEdgeActive.Value = true;
        return new Scope(EdgeRequestContextKey, prior, LocalEdgeActive, priorLocal);
    }

    private sealed class Scope(string key, object? prior, AsyncLocal<bool> local, bool priorLocal) : IDisposable
    {
        public void Dispose()
        {
            if (prior is null) { HostAmbientContext.Store.Remove(key); }
            else { HostAmbientContext.Store.Set(key, prior); }
            local.Value = priorLocal;
        }
    }
}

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
        HostCallerWire.AgencyDelegated when !string.IsNullOrEmpty(wire.AgencyName) => new Agency.Delegated(wire.AgencyName, wire.AgencyOwnerPresentOrigin, wire.AgencyActs ?? []),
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
        wire.AgencyActs = null;
        wire.RemoteVerified = false;
    }

    public static void DelegateTo(HostCallerWire wire, string @delegate)
    {
        ArgumentNullException.ThrowIfNull(wire);
        wire.Agency = HostCallerWire.AgencyDelegated;
        wire.AgencyName = @delegate;
        wire.AgencyOwnerPresentOrigin = false;
        wire.AgencyActs = null;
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
                wire.AgencyActs = delegated.Acts.Count == 0 ? null : [.. delegated.Acts];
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
