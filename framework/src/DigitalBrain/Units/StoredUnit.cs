namespace DigitalBrain.Units;

internal sealed record StoredUnit<TState>(TState? State, PublishedView? View) where TState : class
{
    public StoredUnit() : this(null, null) { }
}
