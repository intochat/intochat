namespace IntoChat.BrainHost.Runtime;

public interface IHostedNeuronTypes
{
    bool IsHosted(string neuronType);

    bool IsContractHosted(Type contract) => false;

    bool TryGetNeuronClass(string neuronType, out Type? neuronClass)
    {
        neuronClass = null;
        return false;
    }
}
