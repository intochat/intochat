using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Testing;

public sealed class TestCallerAmbient : ICallerAmbient, ICallerCarrier
{
    private static readonly AsyncLocal<Caller?> Ambient = new();
    private static readonly AsyncLocal<bool> KernelActive = new();
    private static readonly AsyncLocal<int> NeuronCallDepth = new();

    public static TestCallerAmbient Instance { get; } = new();

    public Caller? Current => Ambient.Value is { } caller && NeuronCallDepth.Value >= 2 && !caller.Inside
        ? new Caller(caller.Actor, caller.Brain, caller.Conversation, caller.Via, inside: true, caller.Software, caller.RemoteVerified, caller.Standing, caller.Agency)
        : Ambient.Value;

    public static IDisposable EnterNeuronInvocation()
    {
        var prior = NeuronCallDepth.Value;
        NeuronCallDepth.Value = prior + 1;
        return new Scope(() => NeuronCallDepth.Value = prior);
    }

    public bool IsKernelActive => KernelActive.Value && Current?.Actor is null or Actor.Kernel;

    public IDisposable Enter(Caller? caller)
    {
        var previousCaller = Ambient.Value;
        var previousKernel = KernelActive.Value;
        Ambient.Value = caller;
        if (caller is not null)
        {
            KernelActive.Value = caller.Actor is Actor.Kernel or Actor.Module or Actor.Scheduler;
        }

        return new Scope(() =>
        {
            Ambient.Value = previousCaller;
            KernelActive.Value = previousKernel;
        });
    }

    public IDisposable EnterKernelScope(bool clearCaller = false)
    {
        var previousKernel = KernelActive.Value;
        KernelActive.Value = true;
        if (!clearCaller)
        {
            return new Scope(() => KernelActive.Value = previousKernel);
        }

        var previousCaller = Ambient.Value;
        Ambient.Value = null;
        return new Scope(() =>
        {
            Ambient.Value = previousCaller;
            KernelActive.Value = previousKernel;
        });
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
