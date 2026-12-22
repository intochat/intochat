using IntoChat.Kernel;
using IntoChat.Signals.Watch;

namespace IntoChat.Host.Client;

internal sealed class OrleansBrain(BrainClient client, string brainId) : ISignalWatch
{
    public T Get<T>(string osFullKey) where T : class => (T)client.Get(typeof(T), osFullKey);

    public T Neuron<T>(string relative) where T : class
        => Get<T>(new DigitalBrain.NeuronId(new DigitalBrain.BrainId(brainId), "neuron", relative).FullKey());

    public IAsyncEnumerable<T> On<T>(object neuron, Func<Task> onSubscribed, CancellationToken cancellationToken = default) where T : DigitalBrain.Signal
        => client.On<T>(neuron, onSubscribed, cancellationToken);

    public IntoChat.Brains.IBrain Self => Get<IntoChat.Brains.IBrain>(IntoChat.Brains.IBrain.Key(brainId));

    public IBrainObserver Kernel => client.Kernel;
}
