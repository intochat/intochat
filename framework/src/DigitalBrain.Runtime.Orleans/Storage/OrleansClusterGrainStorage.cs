using System.Globalization;
using DigitalBrain.Runtime.Orleans.Storage;
using Orleans.Runtime;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans;

/// <summary>
/// Official Orleans <see cref="IGrainStorage"/> adapter for the <c>cluster</c> store, forwarding JSON-encoded grain state
/// to the configured platform <see cref="IGrainStorage"/> (Azure Blob / Azurite, AdoNet PostgreSQL, or LocalFile/Memory)
/// via <see cref="OrleansBrainCoordinator"/> without any custom binary <c>BrainLog</c> segment files.
/// </summary>
internal sealed class OrleansClusterGrainStorage(OrleansBrainCoordinator coordinator, string? fixedBrainScope = null) : IGrainStorage
{
    public async Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var journal = JournalOf(grainId);
        var record = await journal.ReadRawRecordAsync(grainId.ToString(), stateName, CancellationToken.None).ConfigureAwait(false);
        if (record is not null && record.Bytes.Length > 0)
        {
            grainState.State = JournalPayloads.DecodeState<T>(record.Bytes)!;
            grainState.RecordExists = true;
            grainState.ETag = record.Version.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            grainState.RecordExists = false;
            grainState.ETag = null;
        }
    }

    public async Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var journal = JournalOf(grainId);
        var expected = ParseETag(grainState.ETag);
        var encoded = JournalPayloads.EncodeState(grainState.State);
        var write = new DigitalBrain.Kernel.RecordWrite(stateName, DigitalBrain.Kernel.StateChange.Write, encoded, expected);
        var result = await journal.AppendRawAsync(grainId.ToString(), write, null, "", [], CancellationToken.None).ConfigureAwait(false);
        grainState.ETag = result.Sequence.ToString(CultureInfo.InvariantCulture);
        grainState.RecordExists = true;
    }

    public async Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var journal = JournalOf(grainId);
        var expected = ParseETag(grainState.ETag);
        var write = new DigitalBrain.Kernel.RecordWrite(stateName, DigitalBrain.Kernel.StateChange.Clear, ReadOnlyMemory<byte>.Empty, expected);
        await journal.AppendRawAsync(grainId.ToString(), write, null, "", [], CancellationToken.None).ConfigureAwait(false);
        grainState.State = Activator.CreateInstance<T>();
        grainState.RecordExists = false;
        grainState.ETag = null;
    }

    private OrleansBrainJournal JournalOf(GrainId grainId)
        => coordinator.For(fixedBrainScope ?? BrainStorageKeys.BrainOf(grainId.Key.ToString()!));

    private static long? ParseETag(string? etag)
        => string.IsNullOrEmpty(etag)
            ? null
            : long.TryParse(etag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : throw new InconsistentStateException("Stored ETag is not an integer.", string.Empty, etag);
}
