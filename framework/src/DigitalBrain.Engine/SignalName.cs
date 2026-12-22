namespace DigitalBrain.Engine;

public static class SignalName
{
    public static string Of<TSignal>() where TSignal : Signal => Format(typeof(TSignal));

    public static string Of(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Format(signal.GetType());
    }

    private static string Format(Type type)
        => (type.FullName ?? type.Name).Replace('+', '.');
}
