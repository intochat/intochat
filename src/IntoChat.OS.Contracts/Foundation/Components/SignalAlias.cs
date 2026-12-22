using DigitalBrain.Neurons;

namespace DigitalBrain.Components;

public readonly record struct SignalAlias(string Value)
{
    public override string ToString() => Value;
}

public sealed record SignalHandler(
    SignalAlias Alias,
    Type SignalType,
    Func<object, Signal, CancellationToken, Task> Dispatch)
{
    public static SignalHandler For<TScreen, TSignal>(
        string alias,
        Func<TScreen, TSignal, CancellationToken, Task> handle)
        where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(handle);
        return new(new SignalAlias(alias), typeof(TSignal), (target, signal, ct) => handle((TScreen)target, (TSignal)signal, ct));
    }

    public static SignalHandler For<TScreen, TSignal>(
        string alias,
        Func<TScreen, TSignal, Task> handle)
        where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(handle);
        return new(new SignalAlias(alias), typeof(TSignal), (target, signal, _) => handle((TScreen)target, (TSignal)signal));
    }

    public static SignalHandler For<TScreen, TSignal>(
        string alias,
        Func<TScreen, TSignal, CancellationToken, ValueTask> handle)
        where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(handle);
        return new(new SignalAlias(alias), typeof(TSignal), (target, signal, ct) => handle((TScreen)target, (TSignal)signal, ct).AsTask());
    }

    public static SignalHandler For<TScreen, TSignal>(
        string alias,
        Func<TScreen, TSignal, ValueTask> handle)
        where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(handle);
        return new(new SignalAlias(alias), typeof(TSignal), (target, signal, _) => handle((TScreen)target, (TSignal)signal).AsTask());
    }

    public static SignalHandler For<TScreen, TSignal>(
        string alias,
        Action<TScreen, TSignal> handle)
        where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(handle);
        return new(new SignalAlias(alias), typeof(TSignal), (target, signal, _) =>
        {
            handle((TScreen)target, (TSignal)signal);
            return Task.CompletedTask;
        });
    }

    public static SignalHandler For<TScreen, TSignal>(
        string alias,
        Action<TScreen, TSignal, CancellationToken> handle)
        where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(handle);
        return new(new SignalAlias(alias), typeof(TSignal), (target, signal, ct) =>
        {
            handle((TScreen)target, (TSignal)signal, ct);
            return Task.CompletedTask;
        });
    }
}
