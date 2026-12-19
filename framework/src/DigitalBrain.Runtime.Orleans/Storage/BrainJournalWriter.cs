using System.Text.Json;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Signals;

namespace DigitalBrain.Runtime.Orleans;

public enum JournalStateChange
{
    None = 0,
    Write = 1,
    Clear = 2,
}

public sealed record JournalStateWrite(string GrainId, string StateName, JournalStateChange Change, long? ExpectedETag,
    ReadOnlyMemory<byte> Record, string? StateType);

public sealed record JournalSignalWrite(string Type, ReadOnlyMemory<byte> Json);

public sealed record JournalAppendResult(long Sequence, long LastSignal, long LastPosition);

public sealed record JournalStoredState(ReadOnlyMemory<byte> Record, long ETag, string? StateType);

public sealed record JournalSignalEntry(string Publisher, long Sequence, long Position, string Type, ReadOnlyMemory<byte> Json, DateTimeOffset At);

public sealed record JournalSignalPage(long Floor, long Last, IReadOnlyList<JournalSignalEntry> Signals);

public interface IBrainJournalWriter
{
    Task Claim(string brainId, CancellationToken ct);
    Task<JournalAppendResult> Append(string brainId, JournalStateWrite? state, string publisher, IReadOnlyList<JournalSignalWrite> signals, CancellationToken ct);
    Task<JournalStoredState?> ReadState(string brainId, string grainId, string stateName, CancellationToken ct);
    Task<JournalSignalPage> ReadSince(string brainId, long cursor, int limit, CancellationToken ct);
    Task<JournalSignalPage> ReadSince(string brainId, string publisher, long cursor, int limit, CancellationToken ct);
}

internal sealed class BrainJournalWriter(Storage.OrleansBrainCoordinator coordinator) : IBrainJournalWriter
{
    private static readonly JsonDocumentOptions Parse = new() { MaxDepth = 64 };

    public Task Claim(string brainId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(brainId);
        ct.ThrowIfCancellationRequested();
        _ = coordinator.For(brainId);
        return Task.CompletedTask;
    }

    public async Task<JournalAppendResult> Append(string brainId, JournalStateWrite? state, string publisher, IReadOnlyList<JournalSignalWrite> signals, CancellationToken ct)
    {
        ValidateAppend(brainId, state, signals);
        var journal = coordinator.For(brainId);
        JournaledSignalPayload[] encoded = [.. signals.Select(signal => Encode(journal.Payloads, signal))];
        var recordWrite = BuildRecordWrite(state);
        var ownerKey = ResolveOwnerKey(state, publisher);
        var appended = await AppendToJournalAsync(journal, ownerKey, recordWrite, publisher, encoded, ct).ConfigureAwait(false);
        NotifyFanout(journal, publisher, signals, appended);
        return appended;
    }

    public async Task<JournalStoredState?> ReadState(string brainId, string grainId, string stateName, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(brainId);
        var journal = coordinator.For(brainId);
        var ownerKey = NeuronId.TryParse(ExtractNeuronKey(grainId), out var parsedOwner)
            ? Storage.OrleansBrainJournal.GrainOwnerKey(parsedOwner)
            : grainId;
        var record = await journal.ReadRawRecordAsync(ownerKey, stateName, ct).ConfigureAwait(false);
        return record is not null ? new JournalStoredState(record.Bytes, record.Version, record.StateType) : null;
    }

    public async Task<JournalSignalPage> ReadSince(string brainId, long cursor, int limit, CancellationToken ct)
    {
        SignalPage.CheckLimit(limit);
        ct.ThrowIfCancellationRequested();
        var slice = await coordinator.For(brainId).ReadStoredBrainSliceAsync(Math.Max(0, cursor), limit, ct).ConfigureAwait(false);
        return Page(slice);
    }

    public async Task<JournalSignalPage> ReadSince(string brainId, string publisher, long cursor, int limit, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(publisher);
        SignalPage.CheckLimit(limit);
        ct.ThrowIfCancellationRequested();
        var slice = await coordinator.For(brainId).ReadStoredPublisherSliceAsync(publisher, Math.Max(0, cursor), limit, ct).ConfigureAwait(false);
        return Page(slice);
    }

    private static void ValidateAppend(string brainId, JournalStateWrite? state, IReadOnlyList<JournalSignalWrite> signals)
    {
        ArgumentException.ThrowIfNullOrEmpty(brainId);
        ArgumentNullException.ThrowIfNull(signals);
        if (state is null && signals.Count == 0) { throw new ArgumentException("An entry needs a state change or signals.", nameof(signals)); }
        if (state is null) { return; }
        ArgumentException.ThrowIfNullOrEmpty(state.GrainId, nameof(state));
        ArgumentNullException.ThrowIfNull(state.StateName, nameof(state));
        if (!Enum.IsDefined(state.Change)) { throw new ArgumentOutOfRangeException(nameof(state), "Unknown state change."); }
    }

    private static RecordWrite? BuildRecordWrite(JournalStateWrite? state)
        => state is null || state.Change == JournalStateChange.None
            ? null
            : new RecordWrite(
                state.StateName,
                state.Change == JournalStateChange.Write ? StateChange.Write : StateChange.Clear,
                state.Change == JournalStateChange.Write ? state.Record : ReadOnlyMemory<byte>.Empty,
                state.ExpectedETag,
                state.StateType);

    private static string ResolveOwnerKey(JournalStateWrite? state, string publisher)
        => state is not null
            ? (NeuronId.TryParse(ExtractNeuronKey(state.GrainId), out var parsedOwner) ? Storage.OrleansBrainJournal.GrainOwnerKey(parsedOwner) : state.GrainId)
            : publisher;

    private static async Task<JournalAppendResult> AppendToJournalAsync(
        Storage.OrleansBrainJournal journal, string ownerKey, RecordWrite? recordWrite, string publisher, JournaledSignalPayload[] encoded, CancellationToken ct)
    {
        try
        {
            var result = await journal.AppendRawAsync(ownerKey, recordWrite, null, publisher, encoded, ct).ConfigureAwait(false);
            return new JournalAppendResult(result.Sequence, result.LastSignal, result.LastPosition);
        }
        catch (StaleVersionException stale)
        {
            throw new global::Orleans.Storage.InconsistentStateException(
                stale.Message,
                stale.Stored?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
                stale.Expected?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "");
        }
    }

    private static void NotifyFanout(Storage.OrleansBrainJournal journal, string publisher, IReadOnlyList<JournalSignalWrite> signals, JournalAppendResult appended)
    {
        if (signals.Count == 0 || !NeuronId.TryParse(publisher, out var publisherNeuron)) { return; }
        var (_, causationId) = CurrentCause.Stamp();
        var firstSeq = appended.LastSignal - signals.Count + 1;
        for (var i = 0; i < signals.Count; i++)
        {
            using (SignalTelemetry.StartPublish(publisherNeuron, signals[i].Type, firstSeq + i, causationId)) { }
        }
        journal.Fanout?.Appended(publisherNeuron, [.. signals.Select(s => s.Type)], new Position(appended.LastPosition));
    }

    private static string ExtractNeuronKey(string grainId) => SynapseObservation.SubscriberOf(grainId) ?? grainId;

    private static JournalSignalPage Page(StoredSlice slice)
        => new(slice.Floor, slice.Last, [.. slice.Held.Select(item => new JournalSignalEntry(item.Publisher, item.Sequence, item.Position,
            item.Payload.Type, item.Payload.Json, DateTimeOffset.FromUnixTimeMilliseconds(item.AtUnixMs)))]);

    private static JournaledSignalPayload Encode(JournalPayloads payloads, JournalSignalWrite signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ArgumentException.ThrowIfNullOrEmpty(signal.Type, nameof(signal));
        var json = signal.Json.ToArray();
        try { using var _ = JsonDocument.Parse(json, Parse); }
        catch (JsonException error) { throw new JournalPayloadException($"Signal '{signal.Type}' is not valid JSON.", error); }
        var payload = new JournaledSignalPayload(signal.Type, json);
        if (payloads.Types.TryResolve(signal.Type, out _)) { _ = payloads.DecodeSignal(payload); }
        return payload;
    }
}
