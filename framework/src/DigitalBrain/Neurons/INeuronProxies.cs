namespace DigitalBrain.Neurons;

/// <summary>Typed proxies to neurons.</summary>
public interface INeuronProxies
{
    /// <summary>A typed proxy to the neuron with this id.</summary>
    T Get<T>(NeuronId id) where T : class;

    /// <summary>A typed proxy to the default neuron of <typeparamref name="T"/> in <paramref name="brain"/>.</summary>
    T Get<T>(BrainId brain) where T : class => Get<T>(BrainAddress.IdOf(brain, typeof(T)));

    /// <summary>A typed proxy to the neuron of <typeparamref name="T"/> at <paramref name="key"/> in <paramref name="brain"/>.</summary>
    T Get<T>(BrainId brain, string key) where T : class => Get<T>(BrainAddress.IdOf(brain, typeof(T), key));
}
