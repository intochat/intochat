namespace DigitalBrain;

public interface ISynapse
{
    SynapseId Id { get; }

    NeuronTarget Source { get; }

    NeuronTarget Target { get; }
}
