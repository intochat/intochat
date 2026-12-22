using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Engine;
using DigitalBrain.Invocation;
using DigitalBrain.Signals.Watch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Client;

internal static class PlainSubscription
{
    public static IAsyncEnumerable<T> Open<T>(
        IServiceProvider services,
        object source,
        ILogger logger,
        Func<Task> onSubscribed,
        CancellationToken cancellationToken)
        where T : Signal
    {
        var target = source is NeuronProxy proxy
            ? proxy.Target
            : throw new ArgumentException("Subscribe to a plain neuron obtained from this brain's Get.", nameof(source));

        var stream = services.GetRequiredService<ISignalStream>();
        return new WatchStream<T>(async ct =>
        {
            var inner = stream.SubscribeAsync<T>(target.Brain, (NeuronTarget)target, ct);
            logger.LogInformation("SubscriptionReady {Source} {SignalType}", target, typeof(T).Name);
            await Task.CompletedTask;
            return (Unwrap(inner, ct), NoopDisposable.Instance);
        }, cancellationToken, default, onSubscribed);
    }

    private sealed class NoopDisposable : IAsyncDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async IAsyncEnumerable<T> Unwrap<T>(
        IAsyncEnumerable<Impulse<T>> source,
        [EnumeratorCancellation] CancellationToken cancellationToken)
        where T : Signal
    {
        await foreach (var impulse in source.WithCancellation(cancellationToken))
        {
            yield return impulse.Signal;
        }
    }
}
