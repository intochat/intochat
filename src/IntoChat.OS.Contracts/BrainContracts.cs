using DigitalBrain.Signals.Watch;

namespace IntoChat.OS.Host.Brains;

public interface IBrainMembership
{
    Task<string[]> BrainsOf(string personId, CancellationToken cancellationToken = default);
}

public interface IIntoChatOSBrains
{
    ISignalWatch Open(string brainId);

    T Get<T>(string key) where T : class => (T)Get(typeof(T), key);

    object Get(Type contract, string key);

    IAsyncEnumerable<T> On<T>(object neuron, Func<Task> onSubscribed, CancellationToken cancellationToken = default)
        where T : DigitalBrain.Signal;
}
