namespace IntoChat.Host.Persistence;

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
