
namespace DigitalBrain.Kernel;

internal interface IBrainJournal : ISignalHistory
{
    BrainId Brain { get; }

    Task<CommitResult> Append(Commit commit, CancellationToken ct = default);

    Task<JournalRecord?> ReadRecord(NeuronId owner, string name, CancellationToken ct = default);

    Task<CommitResult> CommitAsync(BrainId brain, Commit commit, CancellationToken ct = default) => Append(commit, ct);

    async Task<IReadOnlyList<Signal>> ReadSignalsAsync(BrainId brain, Position from, int count, CancellationToken ct = default)
    {
        var page = await Read(from.Value, count, ct).ConfigureAwait(false);
        return [.. page.Signals.Select(j => j.Signal)];
    }

    async Task<(long Version, ReadOnlyMemory<byte> StateBytes)> LoadStateAsync(BrainId brain, NeuronId neuron, CancellationToken ct = default)
    {
        var record = await ReadRecord(neuron, "state", ct).ConfigureAwait(false);
        return record is null ? (0, ReadOnlyMemory<byte>.Empty) : (record.Version, record.Bytes);
    }
}

internal interface ISignalNudge
{
    Task Appended(NeuronId publisher, IReadOnlyList<JournaledSignal> appended, Position last, CancellationToken ct = default);

    void Appended(NeuronId publisher, IReadOnlyCollection<string> aliases, Position last);

    Task Offered(NeuronId publisher, Signal signal, CancellationToken ct = default);
}
