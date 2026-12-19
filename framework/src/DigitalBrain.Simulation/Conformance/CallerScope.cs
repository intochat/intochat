using DigitalBrain.Access;

namespace DigitalBrain.Testing.Conformance;

public abstract class CallerScope
{
    public abstract IDisposable As(Caller caller);
}

public sealed class AmbientCallerScope(Caller? fallback = null) : CallerScope, ICallerAmbient
{
    public static readonly Caller LocalOwner = new(new Actor.Person("owner", "owner"), new BrainId("owner"));

    private readonly AsyncLocal<Caller?> _current = new();

    public Caller Current => _current.Value ?? fallback ?? LocalOwner;

    Caller? ICallerAmbient.Current => Current;

    public override IDisposable As(Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var previous = _current.Value;
        _current.Value = caller;
        return new Restore(this, previous);
    }

    private sealed class Restore(AmbientCallerScope scope, Caller? previous) : IDisposable
    {
        public void Dispose() => scope._current.Value = previous;
    }
}

public sealed class EdgeCallerScope(EdgeAuthority edge) : CallerScope
{
    public override IDisposable As(Caller caller) => edge.Enter(caller);
}
