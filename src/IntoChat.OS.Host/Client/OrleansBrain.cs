using IntoChat.OS.Kernel;
using IntoChat.OS.Signals.Watch;

namespace IntoChat.OS.Host.Client;

internal sealed class OrleansBrain(BrainClient client, string brainId) : ISignalWatch
{
    public T Get<T>(string osFullKey) where T : class => (T)client.Get(typeof(T), osFullKey);

    public T Neuron<T>(string relative) where T : class
        => Get<T>(new DigitalBrain.NeuronId(new DigitalBrain.BrainId(brainId), "neuron", relative).FullKey());

    public IAsyncEnumerable<T> On<T>(object neuron, Func<Task> onSubscribed, CancellationToken cancellationToken = default) where T : DigitalBrain.Signal
        => client.On<T>(neuron, onSubscribed, cancellationToken);

    public IntoChat.OS.Brains.IBrain Self => Get<IntoChat.OS.Brains.IBrain>(IntoChat.OS.Brains.IBrain.Key(brainId));

    public IBrainObserver Kernel => client.Kernel;
}
