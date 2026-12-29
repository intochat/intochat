using IntoChat.Sdk.Secrets;
using Orleans.Runtime;
using Vaultwarden.Software.Server.Contracts;

namespace Vaultwarden.Software.Server.Internal;

[GenerateSerializer]
internal sealed class VaultwardenSourceState
{
    [Id(0)] public ExternalSecretDescriptor[] CachedDescriptors { get; set; } = [];
}

[GrainType(IVaultwardenSource.TypeName)]
internal sealed class VaultwardenSource(
    [PersistentState("vaultwarden-source", "brain-state")] IPersistentState<VaultwardenSourceState> state,
    VaultwardenApiClient client)
    : Neuron<VaultwardenSourceState>(state), IVaultwardenSource
{
    public async Task<ExternalSecretDescriptor[]> ListDescriptorsAsync(CancellationToken ct = default)
    {
        var items = await client.ListCiphersAsync(Id.Key, ct);
        State.CachedDescriptors = items;
        await Store(State);
        return items;
    }

    public async Task<int> SyncIntoRing0VaultAsync(CancellationToken ct = default)
    {
        var items = await ListDescriptorsAsync(ct);
        return items.Length;
    }
}
