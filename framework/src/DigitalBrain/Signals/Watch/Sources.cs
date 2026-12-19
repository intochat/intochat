using DigitalBrain.Neurons;

namespace DigitalBrain.Signals.Watch;

public abstract class Sources
{
    private protected Sources() { }

    public static Sources Of(params object[] neurons)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        return new Fixed(neurons);
    }

    public static Sources Named<TRegistry, TChange, TMember>(TRegistry registry, Func<TRegistry, CancellationToken, Task<TMember[]>> select)
        where TRegistry : class where TChange : DigitalBrain.Signal where TMember : class
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(select);
        return new Registry<TRegistry, TChange>(registry, async (named, ct) => [.. await select(named, ct).ConfigureAwait(false)]);
    }

    public static IAsyncEnumerable<T> Stream<T>(ISignalWatch brain, Sources sources, CancellationToken cancellationToken) where T : DigitalBrain.Signal
        => SourceSet.Open<T>(brain, sources, null, coalesce: false, cancellationToken);

    public static IAsyncEnumerable<T> Stream<T>(ISignalWatch brain, Sources sources, Func<Task>? subscribed, Action? reselected,
        CancellationToken cancellationToken) where T : DigitalBrain.Signal
        => SourceSet.Open<T>(brain, sources, subscribed, coalesce: false, cancellationToken, reselected);

    public static Task React<T>(ISignalWatch brain, Sources sources, Func<CancellationToken, Task> rebuild, CancellationToken cancellationToken) where T : DigitalBrain.Signal
        => Reaction.Run<T>(brain, sources, rebuild, cancellationToken);

    internal abstract Task<object[]> SelectAsync(CancellationToken cancellationToken);

    internal abstract IAsyncEnumerable<object> Changes(ISignalWatch brain, Func<Task> onSubscribed, CancellationToken cancellationToken);

    internal bool IsFixed => this is Fixed;

    private sealed class Fixed(object[] neurons) : Sources
    {
        internal override Task<object[]> SelectAsync(CancellationToken cancellationToken) => Task.FromResult<object[]>([.. neurons]);
        internal override IAsyncEnumerable<object> Changes(ISignalWatch brain, Func<Task> onSubscribed, CancellationToken cancellationToken) => Empty();
        private static async IAsyncEnumerable<object> Empty() { await Task.CompletedTask; yield break; }
    }

    private sealed class Registry<TRegistry, TChange>(TRegistry registry, Func<TRegistry, CancellationToken, Task<object[]>> select) : Sources
        where TRegistry : class where TChange : DigitalBrain.Signal
    {
        internal override Task<object[]> SelectAsync(CancellationToken cancellationToken) => select(registry, cancellationToken);

        internal override async IAsyncEnumerable<object> Changes(ISignalWatch brain, Func<Task> onSubscribed,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await foreach (var change in brain.On<TChange>(registry, onSubscribed, cancellationToken).ConfigureAwait(false)) { yield return change; }
        }
    }
}
