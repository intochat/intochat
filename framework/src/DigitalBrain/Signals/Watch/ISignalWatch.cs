using DigitalBrain.Neurons;

namespace DigitalBrain.Signals.Watch;

public interface ISignalWatch
{
    IAsyncEnumerable<T> On<T>(object neuron, CancellationToken cancellationToken = default) where T : DigitalBrain.Signal
        => On<T>(neuron, static () => Task.CompletedTask, cancellationToken);

    IAsyncEnumerable<T> On<T>(object neuron, Func<Task> onSubscribed, CancellationToken cancellationToken = default) where T : DigitalBrain.Signal;
}
