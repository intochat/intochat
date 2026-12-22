namespace IntoChat.Signals.Watch;

public interface ISelectiveWatch
{
    IAsyncEnumerable<T> On<T>(object neuron, string selector, Func<Task> onSubscribed, CancellationToken cancellationToken = default) where T : DigitalBrain.Signal;
}
