using IntoChat.Sdk.Secrets;
using OnePassword.Software.Connect.Contracts;
using Orleans.Runtime;

namespace OnePassword.Software.Connect.Internal;

[GenerateSerializer]
internal sealed class OnePasswordSourceState
{
    [Id(0)] public ExternalSecretDescriptor[] CachedDescriptors { get; set; } = [];
}

[GrainType(IOnePasswordSource.TypeName)]
internal sealed class OnePasswordSource(
    [PersistentState("onepassword-source", "brain-state")] IPersistentState<OnePasswordSourceState> state,
    OnePasswordConnectClient client)
    : Neuron<OnePasswordSourceState>(state), IOnePasswordSource
{
    public async Task<ExternalSecretDescriptor[]> ListDescriptorsAsync(CancellationToken ct = default)
    {
        var items = await client.ListVaultItemsAsync(Id.Key, ct);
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
