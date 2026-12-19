namespace DigitalBrain.Neurons;

public interface INeuronProxies
{
    T Get<T>(NeuronId id) where T : class;

    T Get<T>(BrainId brain) where T : class => Get<T>(BrainAddress.IdOf(brain, typeof(T)));

    T Get<T>(BrainId brain, string key) where T : class => Get<T>(BrainAddress.IdOf(brain, typeof(T), key));
}
