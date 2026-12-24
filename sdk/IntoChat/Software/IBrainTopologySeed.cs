namespace IntoChat.Host.Runtime;

public interface IBrainTopologySeed
{
    string RootNeuronType { get; }

    NeuronId RootId(BrainId brainId);

    ISynapse[] SystemSynapses(BrainId brainId);
}
