using System.Collections.Concurrent;

namespace DigitalBrain.Engine;

public static class SignalName
{
    private static readonly ConcurrentDictionary<Type, string> Cache = new();

    public static string Of<TSignal>() where TSignal : Signal => Format(typeof(TSignal));

    public static string Of(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Format(signal.GetType());
    }

    private static string Format(Type type)
        => Cache.GetOrAdd(type, static t => (t.FullName ?? t.Name).Replace('+', '.'));
}
