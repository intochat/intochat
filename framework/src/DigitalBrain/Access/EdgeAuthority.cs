#pragma warning disable CA1822 // Mark members as static

using System.Reflection;
using DigitalBrain.Modules;

namespace DigitalBrain.Access;

/// <summary>
/// Edge minting authority for callers. Handed to trusted edge adapters and host initialization.
/// Has no public constructor; only authorized hosts can instantiate it.
/// </summary>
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

    /// <summary>The currently active caller on this authority's carrier, or null when none is established.</summary>
    public Caller? Current => _carrier.Current;

    /// <summary>True when an authorized in-process kernel scope or kernel caller is active on this carrier.</summary>
    public bool IsKernelActive => _carrier.IsKernelActive;

    /// <summary>Mints a human person caller.</summary>
    public Caller Person(string principal, string account, BrainId brain, string? conversation = null)
        => new(new Actor.Person(principal, account), brain, conversation);

    /// <summary>Mints an agent caller acting on behalf of a human person.</summary>
    public Caller Agent(Actor.Person forPerson, BrainId brain, string? conversation = null)
        => new(new Actor.Agent(forPerson), brain, conversation);

    /// <summary>Mints an application caller acting on behalf of a human person.</summary>
    public Caller App(string key, Actor.Person forPerson, BrainId brain, string? conversation = null)
        => new(new Actor.App(key, forPerson), brain, conversation);

    /// <summary>Mints a restricted guest caller without direct human person authority.</summary>
    public Caller Guest(string principal, string account, BrainId brain, string? conversation = null)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(account);
        return new(new Actor.App("guest", new Actor.Person(principal, account)), brain, conversation);
    }

    /// <summary>Mints a relayed human person caller without direct edge authority.</summary>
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

    /// <summary>
    /// Mints a human person caller authenticated through a cryptographically verified remote sealed brain envelope,
    /// optionally carrying a cryptographically verified <paramref name="via"/> relay neuron in <paramref name="brain"/>. The sender
    /// brain names the person, so they are never in person here: their agency is delegated to the relay, whatever the position.
    /// </summary>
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

    // The delegate a person the cross-cloud relay verified acts through when no relay neuron is named.
    private const string RemoteDelegate = "remote";

    /// <summary>
    /// Mints a caller for <paramref name="delegate"/>, a declared <see cref="OwnerDelegateAttribute"/>, acting for <paramref name="forPerson"/>
    /// while they are away: the person, inside the cluster, via <paramref name="via"/>, with <see cref="Agency.Delegated"/> naming the
    /// delegate and its declared acts. Standing starts at <see cref="Standing.None"/>:
    /// only the edge's membership decision proves standing.
    /// </summary>
    public Caller OnBehalfOf(Actor.Person forPerson, BrainId brain, Type @delegate, NeuronId? via = null, string? conversation = null)
    {
        ArgumentNullException.ThrowIfNull(forPerson);
        ArgumentNullException.ThrowIfNull(@delegate);
        var declared = @delegate.GetCustomAttribute<OwnerDelegateAttribute>(inherit: false)
            ?? throw new ArgumentException($"{@delegate.Name} is not a declared [OwnerDelegate].", nameof(@delegate));
        return new(forPerson, brain, conversation, via, inside: true, agency: new Agency.Delegated(declared.Name, OwnerPresentOrigin: false, declared.Acts));
    }

    /// <summary>
    /// Internal: only the edge's membership decision (BrainRouteGroups.Stood) proves standing.
    /// The edge's caller with <paramref name="standing"/>, the standing the edge's membership decision proved for its person in its
    /// brain. When <paramref name="presentEdgeApp"/> is true the edge has proven the person's live session behind an edge app it
    /// names, and an owner's call through it gets the owner surface <c>edge:{key}</c>. Any standing <paramref name="caller"/> already
    /// carried is replaced: every edge recomputes it.
    /// </summary>
    internal Caller Stand(Caller caller, Standing standing, bool presentEdgeApp = false)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var direct = caller.Via is null && !caller.Inside;
        // Standing is proven here; agency is not: the caller keeps the agency it carries (a relayed, delegated or remote person moved
        // into this brain stays so), and only the edge app the edge proved its owner present on rises to its owner surface.
        var agency = presentEdgeApp && direct && standing == Standing.Owner && caller.Actor is Actor.App app && caller.Agency is Agency.App
            ? new Agency.OwnerSurface(Caller.EdgeSurface(app.Key))
            : caller.Actor is Actor.App edgeApp && caller.Agency is Agency.OwnerSurface
                ? new Agency.App(edgeApp.Key)
                : caller.Agency;
        return caller.WithAuthority(caller.For is null ? Standing.None : standing, agency);
    }

    /// <summary>
    /// <paramref name="caller"/>, the edge's caller, acting in <paramref name="brain"/> (a route or a message names it): the same actor,
    /// conversation, position, agency and remote provenance, so a relayed, delegated or remote person is never upgraded to a person
    /// in person by the move. Standing carries only within the same brain; another brain's edge proves its own.
    /// </summary>
    public Caller ActingIn(Caller caller, BrainId brain)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.ActingIn(brain);
    }

    /// <summary>Mints an internal module caller.</summary>
    public Caller Module(string id, BrainId brain)
        => new(new Actor.Module(id), brain, inside: true);

    /// <summary>Mints a scheduler caller.</summary>
    public Caller Scheduler(BrainId brain)
        => new(new Actor.Scheduler(), brain, inside: true);

    /// <summary>Mints a kernel caller.</summary>
    public Caller Kernel(BrainId brain)
        => Caller.OfKernel(brain);

    /// <summary>Enters the ambient execution frame of <paramref name="caller"/>.</summary>
    public IDisposable Enter(Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return _carrier.Enter(caller.WithoutComponent());
    }

    /// <summary>Enters a kernel execution frame for the given <paramref name="brain"/>.</summary>
    public IDisposable EnterKernel(BrainId brain) => _carrier.Enter(Caller.OfKernel(brain));

    /// <summary>Runs <paramref name="call"/> inside a kernel execution frame for <paramref name="brain"/>.</summary>
    public async Task<T> AsKernel<T>(BrainId brain, Func<Task<T>> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        using (EnterKernel(brain))
        {
            return await call().ConfigureAwait(false);
        }
    }

    /// <summary>Enters an authorized in-process host scope without altering the ambient caller.</summary>
    public IDisposable EnterInProcess() => _carrier.EnterKernelScope(clearCaller: false);

    /// <summary>Clears any inherited caller and enters an authorized unstamped in-process kernel scope.</summary>
    public IDisposable ClearCaller() => _carrier.EnterKernelScope(clearCaller: true);
}
#pragma warning restore CA1822
