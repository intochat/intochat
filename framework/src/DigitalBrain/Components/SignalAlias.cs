using DigitalBrain.Neurons;

namespace DigitalBrain.Components;

/// <summary>Strongly-typed journal alias for a signal handled by a component.</summary>
public readonly record struct SignalAlias(string Value)
{
    /// <inheritdoc />
    public override string ToString() => Value;
}

/// <summary>A compile-time signal handler binding for a component: its alias, concrete signal type, and direct-call dispatcher.</summary>
public sealed record SignalHandler(
    SignalAlias Alias,
    Type SignalType,
    Func<object, Signal, CancellationToken, Task> Dispatch)
{
    /// <summary>Creates a handler for an asynchronous <see cref="Task"/> method accepting a <see cref="CancellationToken"/>.</summary>
    public static SignalHandler For<TScreen, TSignal>(
        string alias,
        Func<TScreen, TSignal, CancellationToken, Task> handle)
        where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(handle);
        return new(new SignalAlias(alias), typeof(TSignal), (target, signal, ct) => handle((TScreen)target, (TSignal)signal, ct));
    }

    /// <summary>Creates a handler for an asynchronous <see cref="Task"/> method without a <see cref="CancellationToken"/>.</summary>
    public static SignalHandler For<TScreen, TSignal>(
        string alias,
        Func<TScreen, TSignal, Task> handle)
        where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(handle);
        return new(new SignalAlias(alias), typeof(TSignal), (target, signal, _) => handle((TScreen)target, (TSignal)signal));
    }

    /// <summary>Creates a handler for an asynchronous <see cref="ValueTask"/> method accepting a <see cref="CancellationToken"/>.</summary>
    public static SignalHandler For<TScreen, TSignal>(
        string alias,
        Func<TScreen, TSignal, CancellationToken, ValueTask> handle)
        where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(handle);
        return new(new SignalAlias(alias), typeof(TSignal), (target, signal, ct) => handle((TScreen)target, (TSignal)signal, ct).AsTask());
    }

    /// <summary>Creates a handler for an asynchronous <see cref="ValueTask"/> method without a <see cref="CancellationToken"/>.</summary>
    public static SignalHandler For<TScreen, TSignal>(
        string alias,
        Func<TScreen, TSignal, ValueTask> handle)
        where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(handle);
        return new(new SignalAlias(alias), typeof(TSignal), (target, signal, _) => handle((TScreen)target, (TSignal)signal).AsTask());
    }

    /// <summary>Creates a handler for a synchronous <see cref="Action{TScreen, TSignal}"/> method.</summary>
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

    /// <summary>Creates a handler for a synchronous <see cref="Action{TScreen, TSignal, CancellationToken}"/> method.</summary>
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
