using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using DigitalBrain.Kernel;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Storage;

[global::Orleans.GenerateSerializer, global::Orleans.Alias("storage.orleans-neuron-record")]
public sealed class StoredNeuronRecord
{
    [Id(0)]
    public byte[] Bytes { get; set; } = [];

    [Id(1)]
    public long Version { get; set; }

    [Id(2)]
    public string? StateType { get; set; }
}

[global::Orleans.GenerateSerializer, global::Orleans.Alias("storage.brain-signal-frame")]
public sealed record BrainSignalBroadcastFrame(
    [property: Id(0)] string BrainId,
    [property: Id(1)] long Sequence,
    [property: Id(2)] long Position,
    [property: Id(3)] string Publisher,
    [property: Id(4)] string Alias,
    [property: Id(5)] byte[] Json,
    [property: Id(6)] string? TraceId,
    [property: Id(7)] string? CausationId,
    [property: Id(8)] long AtUnixMs);

internal sealed record PersistedPublisherMark(
    string Publisher,
    long Floor,
    long FloorPosition,
    long Last,
    long LastPosition);

internal sealed record PersistedTrimmedRange(
    string Publisher,
    long FirstPosition,
    long LastPosition,
    long FirstSignal,
    long LastSignal);

internal sealed record PersistedHeldBatch(
    long Sequence,
    string Publisher,
    JournaledSignalPayload[] Signals,
    long FirstSignal,
    long FirstPosition,
    long AtUnixMs);

internal sealed record PersistedNeuronRecord(
    string Name,
    byte[] Bytes,
    long Version,
    string? StateType);

internal sealed record PersistedOwnerRecords(
    string Owner,
    PersistedNeuronRecord[] Records);

internal sealed record PersistedBrainOutbox(
    long Sequence,
    long Position,
    PersistedPublisherMark[] Marks,
    PersistedTrimmedRange[] Trimmed,
    PersistedHeldBatch[] Held,
    string[] SubscriptionOwners,
    PersistedOwnerRecords[]? Records = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(StoredNeuronRecord))]
[JsonSerializable(typeof(PersistedBrainOutbox))]
internal partial class BrainOutboxJsonContext : JsonSerializerContext;

internal readonly record struct AppendedSignalBatch(
    long BatchSequence,
    long FirstSequence,
    Position FirstPosition,
    DateTimeOffset At,
    IReadOnlyList<JournaledSignal> Journaled);

internal sealed class EphemeralGrainStorage : IGrainStorage
{
    private readonly ConcurrentDictionary<string, (object? State, string ETag)> _states = new(StringComparer.Ordinal);

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Grain state types and their parameterless constructors are preserved by AotPreservationGenerator and Orleans serializers.")]
    public Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        if (_states.TryGetValue($"{grainId}|{stateName}", out var record) && record.State is T typed)
        {
            grainState.State = typed;
            grainState.ETag = record.ETag;
            grainState.RecordExists = true;
        }
        else
        {
            grainState.State = Activator.CreateInstance<T>()!;
            grainState.ETag = null;
            grainState.RecordExists = false;
        }
        return Task.CompletedTask;
    }

    public Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var nextEtag = Guid.NewGuid().ToString("N");
        _states[$"{grainId}|{stateName}"] = (grainState.State, nextEtag);
        grainState.ETag = nextEtag;
        grainState.RecordExists = true;
        return Task.CompletedTask;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Grain state types and their parameterless constructors are preserved by AotPreservationGenerator and Orleans serializers.")]
    public Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        _ = _states.TryRemove($"{grainId}|{stateName}", out _);
        grainState.State = Activator.CreateInstance<T>()!;
        grainState.ETag = null;
        grainState.RecordExists = false;
        return Task.CompletedTask;
    }

    internal async Task CopyAllToAsync(
        IGrainStorage destination,
        Func<string, string, StoredNeuronRecord, StoredNeuronRecord>? transform,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(destination);
        foreach (var (compositeKey, record) in _states.ToArray())
        {
            ct.ThrowIfCancellationRequested();
            if (record.State is not StoredNeuronRecord stored) { continue; }
            var pipe = compositeKey.LastIndexOf('|');
            if (pipe <= 0) { continue; }
            var rawGrain = compositeKey[..pipe];
            var stateName = compositeKey[(pipe + 1)..];
            if (!GrainId.TryParse(rawGrain, out var grainId)) { continue; }
            var next = transform is not null ? transform(rawGrain, stateName, stored) : stored;
            await destination.WriteStateAsync(stateName, grainId, new GrainState<StoredNeuronRecord>(next)).ConfigureAwait(false);
        }
    }
}
