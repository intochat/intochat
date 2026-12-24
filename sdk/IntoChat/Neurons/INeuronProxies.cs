namespace IntoChat.Neurons;

public interface INeuronProxies
{
    T Get<T>(NeuronId id) where T : class;

    T Get<T>(BrainId brain) where T : class => Get<T>(BrainAddress.IdOf(brain, typeof(T)));

    T Get<T>(BrainId brain, string key) where T : class => Get<T>(BrainAddress.IdOf(brain, typeof(T), key));

    T Get<T>(string key) where T : class => Get<T>(IntoChat.Contracts.PlainNeuronContracts.IdOf(typeof(T), key));
}
