using DigitalBrain.Access;

namespace DigitalBrain.Testing;

public sealed class TestCallerAmbient : ICallerAmbient, ICallerCarrier
{
    private static readonly AsyncLocal<Caller?> Ambient = new();
    private static readonly AsyncLocal<bool> KernelActive = new();

    public static TestCallerAmbient Instance { get; } = new();

    public Caller? Current => Ambient.Value;

    public bool IsKernelActive => KernelActive.Value;

    public IDisposable Enter(Caller? caller)
    {
        var previous = Ambient.Value;
        Ambient.Value = caller;
        return new Scope(() => Ambient.Value = previous);
    }

    public IDisposable EnterKernelScope(bool active = true)
    {
        var previous = KernelActive.Value;
        KernelActive.Value = active;
        return new Scope(() => KernelActive.Value = previous);
    }

    private sealed class Scope(Action restore) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            restore();
        }
    }
}

public static class TestCallers
{
    public static Caller Owner(string brain = "owner") => Owner(new BrainId(brain));

    public static Caller Owner(BrainId brain)
        => Stand(new Caller(new Actor.Person("owner", "owner"), brain), Standing.Owner);

    public static Caller Guest(string account = "guest", string brain = "owner")
    {
        var principal = string.IsNullOrWhiteSpace(account) ? "guest" : account;
        return new Caller(new Actor.App("guest", new Actor.Person(principal, principal)), new BrainId(brain));
    }

    public static Caller Stand(string account = "owner", string brain = "owner")
    {
        var principal = string.IsNullOrWhiteSpace(account) ? "owner" : account;
        return Stand(new Caller(new Actor.Person(principal, principal), new BrainId(string.IsNullOrWhiteSpace(brain) ? principal : brain)), Standing.Owner);
    }

    public static Caller Stand(Caller caller, Standing standing)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.WithAuthority(caller.For is null ? Standing.None : standing, caller.Agency);
    }

    public static Caller Scheduler(string brain = "owner") => Caller.OfScheduler(new BrainId(brain));

    public static Caller With(Caller caller, params string[] scopes)
    {
        _ = scopes;
        return caller;
    }

    public static Caller With(Caller caller, Standing standing, Agency? agency = null)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.WithAuthority(caller.For is null ? Standing.None : standing, agency ?? caller.Agency);
    }

    public static Caller Hop(Caller caller, NeuronId via, string? fromClass = null)
    {
        _ = via;
        _ = fromClass;
        return caller;
    }
}
