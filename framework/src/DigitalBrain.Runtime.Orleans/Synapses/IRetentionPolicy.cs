namespace DigitalBrain.Runtime.Orleans.Synapses;

public interface IRetentionPolicy
{
    ValueTask<long> FloorFor(string brainKey, NeuronId publisher, long last, Func<TimeSpan, long> countNewerThan, CancellationToken ct);
}

internal interface ISynapseCursorLookup
{
    ValueTask<long?> LowestLive(string brainKey, NeuronId publisher);
}
