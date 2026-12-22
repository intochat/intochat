namespace DigitalBrain;

public abstract record Signal;

public static class SignalTypes
{
    public static string Of<TSignal>() where TSignal : Signal => typeof(TSignal).FullName ?? typeof(TSignal).Name;

    public static string Of(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var type = signal.GetType();
        return type.FullName ?? type.Name;
    }
}

public readonly record struct Impulse<TSignal>(
    CauseId Cause,
    NeuronId? Source,
    TSignal Signal) where TSignal : Signal;
