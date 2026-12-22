using Orleans.Runtime;

namespace IntoChat.OS.Host.Persistence;

[GenerateSerializer]
public sealed class PersistedNeuronStateEnvelope
{
    [Id(0)]
    public string? JsonPayload { get; set; }

    [Id(1)]
    public string? StateTypeName { get; set; }

    [Id(2)]
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public interface INeuronPersistentStateGrain : IGrainWithStringKey
{
    Task<PersistedNeuronStateEnvelope?> ReadAsync();

    Task WriteAsync(PersistedNeuronStateEnvelope envelope);

    Task ClearAsync();
}

public sealed class NeuronPersistentStateGrain(
    [PersistentState("neuronState", HostOrleansPostgresExtensions.BrainStateStorageName)]
    IPersistentState<PersistedNeuronStateEnvelope> state) : Grain, INeuronPersistentStateGrain
{
    public Task<PersistedNeuronStateEnvelope?> ReadAsync()
        => Task.FromResult(state.RecordExists ? state.State : null);

    public async Task WriteAsync(PersistedNeuronStateEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        state.State = envelope;
        await state.WriteStateAsync();
    }

    public async Task ClearAsync()
    {
        if (state.RecordExists)
        {
            await state.ClearStateAsync();
        }
    }
}
