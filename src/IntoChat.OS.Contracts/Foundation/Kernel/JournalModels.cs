namespace DigitalBrain.Kernel;

internal interface ISignalSpan
{
    string Publisher { get; }
    long FirstSignal { get; }
    long FirstPosition { get; }
    int SignalCount { get; }
}

internal sealed record RecordWrite(string Name, StateChange Change, ReadOnlyMemory<byte> Bytes, long? Expected, string? Type = null);
internal sealed record JournalRecord(ReadOnlyMemory<byte> Bytes, long Version, string? Type = null);
internal readonly record struct PublisherRange(long Floor, long Last, long LastPosition = 0);
internal readonly record struct TrimmedRange(string Publisher, long FirstPosition, long LastPosition, long FirstSignal, long LastSignal);

internal sealed record JournalEntry<TSignal>(
    long Sequence,
    string Owner,
    RecordWrite? State,
    RecordWrite? Side,
    string Publisher,
    IReadOnlyList<TSignal> Signals,
    long FirstSignal,
    long FirstPosition,
    long AtUnixMs) : ISignalSpan
{
    int ISignalSpan.SignalCount => Signals.Count;
}
