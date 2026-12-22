namespace DigitalBrain;

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class SynapseAttribute : Attribute
{
    private const string DefaultKey = "default";

    public SynapseAttribute(Type from, string into)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(into);
        if (!typeof(DigitalBrain.Signal).IsAssignableFrom(from))
        {
            throw new ArgumentException($"{from.FullName} is not a Signal type.", nameof(from));
        }

        Signal = from;
        (State, Key) = Target(into);
    }

    public SynapseAttribute(string signalAlias, string into)
    {
        ArgumentException.ThrowIfNullOrEmpty(signalAlias);
        ArgumentNullException.ThrowIfNull(into);
        SignalAlias = signalAlias;
        (State, Key) = Target(into);
    }

    private static (string State, string Key) Target(string into)
    {
        var slash = into.IndexOf('/', StringComparison.Ordinal);
        var state = slash < 0 ? into : into[..slash];
        var key = slash < 0 ? DefaultKey : into[(slash + 1)..];
        if (state.Length == 0)
        {
            throw new ArgumentException("The state alias must not be empty.", nameof(into));
        }

        if (key.Length == 0)
        {
            throw new ArgumentException("The state key after the slash must not be empty.", nameof(into));
        }

        return (state, key);
    }

    public SynapseAttribute(string from)
    {
        ArgumentException.ThrowIfNullOrEmpty(from);
        State = from;
    }

    public Type? Signal { get; }

    public string? SignalAlias { get; }

    public string State { get; }

    public string Key { get; } = DefaultKey;

    public string? Every { get; init; }
}
