using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain.Modules;

namespace DigitalBrain.Access;

[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Instance authority fluent API.")]
public sealed class EdgeAuthority
{
    private readonly ICallerCarrier _carrier;

    internal EdgeAuthority(ICallerCarrier carrier)
    {
        ArgumentNullException.ThrowIfNull(carrier);
        _carrier = carrier;
    }

    internal static EdgeAuthority CreateInternal(ICallerCarrier? carrier = null) =>
        new(carrier ?? NullCarrier.Instance);

    private sealed class NullCarrier : ICallerCarrier
    {
        public static readonly NullCarrier Instance = new();
        public Caller? Current => null;
        public bool IsKernelActive => false;
        public IDisposable Enter(Caller? caller) => NoOpDisposable.Instance;
        public IDisposable EnterKernelScope(bool clearCaller) => NoOpDisposable.Instance;
        private sealed class NoOpDisposable : IDisposable { public static readonly NoOpDisposable Instance = new(); public void Dispose() { } }
    }

    public Caller? Current => _carrier.Current;

    public bool IsKernelActive => _carrier.IsKernelActive;

    public Caller Person(string principal, string account, BrainId brain, string? conversation = null)
        => new(new Actor.Person(principal, account), brain, conversation);

    public Caller Agent(Actor.Person forPerson, BrainId brain, string? conversation = null)
        => new(new Actor.Agent(forPerson), brain, conversation);

    public Caller App(string key, Actor.Person forPerson, BrainId brain, string? conversation = null)
        => new(new Actor.App(key, forPerson), brain, conversation);

    public Caller Guest(string principal, string account, BrainId brain, string? conversation = null)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(account);
        return new(new Actor.App("guest", new Actor.Person(principal, account)), brain, conversation);
    }

    public Caller RelayedPerson(string principal, string account, BrainId brain, NeuronId? via = null, string? conversation = null, bool inside = true)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(account);
        if (via is null && !inside)
        {
            throw new ArgumentException("A relayed person must specify an intermediary neuron or inside=true so Direct remains false.", nameof(via));
        }
        return new(new Actor.Person(principal, account), brain, conversation, via, inside);
    }

    public Caller VerifiedRemotePerson(string principal, string account, BrainId brain, NeuronId? via = null, string? conversation = null)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(account);
        if (via is { } relay && relay.Brain != brain)
        {
            throw new ArgumentException("Verified remote Via neuron must belong to the authenticated sender brain.", nameof(via));
        }
        return new(new Actor.Person(principal, account), brain, conversation, via, inside: via is not null, remoteVerified: true,
            agency: Agency.Delegated.Undeclared(via?.Type ?? RemoteDelegate));
    }

    private const string RemoteDelegate = "remote";

    public Caller OnBehalfOf(Actor.Person forPerson, BrainId brain, Type @delegate, NeuronId? via = null, string? conversation = null)
    {
        ArgumentNullException.ThrowIfNull(forPerson);
        ArgumentNullException.ThrowIfNull(@delegate);
        var declared = @delegate.GetCustomAttribute<OwnerDelegateAttribute>(inherit: false)
            ?? throw new ArgumentException($"{@delegate.Name} is not a declared [OwnerDelegate].", nameof(@delegate));
        return new(forPerson, brain, conversation, via, inside: true, agency: new Agency.Delegated(declared.Name, OwnerPresentOrigin: false, declared.Acts));
    }

    internal Caller Stand(Caller caller, Standing standing, bool presentEdgeApp = false)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var direct = caller.Via is null && !caller.Inside;
        var agency = presentEdgeApp && direct && standing == Standing.Owner && caller.Actor is Actor.App app && caller.Agency is Agency.App
            ? new Agency.OwnerSurface(Caller.EdgeSurface(app.Key))
            : caller.Actor is Actor.App edgeApp && caller.Agency is Agency.OwnerSurface
                ? new Agency.App(edgeApp.Key)
                : caller.Agency;
        return caller.WithAuthority(caller.For is null ? Standing.None : standing, agency);
    }

    public Caller ActingIn(Caller caller, BrainId brain)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.ActingIn(brain);
    }

    public Caller Module(string id, BrainId brain)
        => new(new Actor.Module(id), brain, inside: true);

    public Caller Scheduler(BrainId brain)
        => new(new Actor.Scheduler(), brain, inside: true);

    public Caller Kernel(BrainId brain)
        => Caller.OfKernel(brain);

    public IDisposable Enter(Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return _carrier.Enter(caller.WithoutComponent());
    }

    public IDisposable EnterKernel(BrainId brain) => _carrier.Enter(Caller.OfKernel(brain));

    public async Task<T> AsKernel<T>(BrainId brain, Func<Task<T>> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        using (EnterKernel(brain))
        {
            return await call().ConfigureAwait(false);
        }
    }

    public IDisposable EnterInProcess() => _carrier.EnterKernelScope(clearCaller: false);

    public IDisposable ClearCaller() => _carrier.EnterKernelScope(clearCaller: true);
}
