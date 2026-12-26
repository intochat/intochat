using IntoChat.Capabilities.Secrets;
using IntoChat.Contracts;
using IntoChat.Neurons;
using Orleans.Concurrency;

namespace IntoChat.Sdk.Secrets;

[GenerateSerializer, Immutable, Alias("secrets.external.descriptor")]
public sealed record ExternalSecretDescriptor(
    [property: Id(0)] string ItemId,
    [property: Id(1)] string Title,
    [property: Id(2)] string VaultName,
    [property: Id(3)] SecretRef BoundSlotRef);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IExternalSecretSource : INeuron
{
    const string TypeName = "secrets.external-source";

    /// <summary>Returns opaque SecretRef descriptors only; plaintext secret values never cross grain boundaries.</summary>
    [ReadOnly]
    Task<ExternalSecretDescriptor[]> ListDescriptorsAsync(CancellationToken ct = default);

    Task<int> SyncIntoRing0VaultAsync(CancellationToken ct = default);
}
