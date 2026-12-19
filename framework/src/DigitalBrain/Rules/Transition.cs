namespace DigitalBrain.Rules;

public sealed record Transition<T>(T Next, IReadOnlyList<Signal> Signals)
{
    public Transition(T next) : this(next, []) { }
}

public union Outcome<T>(Transition<T>, Refusal);
