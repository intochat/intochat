using System.Diagnostics.CodeAnalysis;

namespace IntoChat.Sdk.Sandbox.Hosting;

public interface IHostedNeuronTypes
{
    bool IsHosted(string neuronType);
    bool IsContractHosted(Type contractType);
    bool TryGetNeuronClass(string neuronType, [NotNullWhen(true)] out Type? clrType);
}
