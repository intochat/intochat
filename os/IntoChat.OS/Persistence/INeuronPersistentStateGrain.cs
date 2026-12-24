namespace IntoChat.Host.Persistence;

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
