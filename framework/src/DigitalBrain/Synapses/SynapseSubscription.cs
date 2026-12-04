using DigitalBrain.Neurons;

namespace DigitalBrain.Synapses;

/// <summary>
/// Domain value object representing a validated durable synapse subscription between a subscriber and publisher neuron.
/// </summary>
public sealed record SynapseSubscription(NeuronId Subscriber, NeuronId Publisher, string[] Aliases)
{
    public static SynapseSubscription Create(
        NeuronId subscriber,
        NeuronId publisher,
        string[] aliases,
        bool isStateless,
        string? subscriberClassName = null)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        if (isStateless)
        {
            var name = subscriberClassName ?? subscriber.Type;
            throw new InvalidOperationException($"{name} is a [StatelessNeuron] class: stateless activations own no durable synapse.");
        }
        if (publisher == subscriber)
        {
            throw new ArgumentException("A neuron does not subscribe to itself.", nameof(publisher));
        }
        if (aliases.Length == 0)
        {
            throw new ArgumentException("A synapse names at least one signal alias.", nameof(aliases));
        }
        if (aliases.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("A signal alias is empty.", nameof(aliases));
        }
        if (publisher.Brain != subscriber.Brain)
        {
            throw new UnauthorizedAccessException($"Neuron {subscriber} may not subscribe to {publisher} of another brain.");
        }

        return new SynapseSubscription(subscriber, publisher, [.. aliases.Distinct(StringComparer.Ordinal)]);
    }
}
