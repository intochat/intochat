using Orleans;

namespace DigitalBrain.Runtime.Orleans;

internal enum BrainRecordChange { None, Write, Clear }

internal enum BrainLogFormat : byte { Legacy = 0, Framed = 1, Json = 2 }

[GenerateSerializer, Alias("storage.brain-record")]
internal sealed record BrainRecord([property: Id(0)] byte[] Record, [property: Id(1)] long ETag, [property: Id(2)] string? Type = null);

[GenerateSerializer, Alias("storage.journaled-signal")]
internal sealed record JournaledSignalPayload([property: Id(0)] string Type, [property: Id(1)] byte[] Json,
    [property: Id(2)] string? TraceId = null, [property: Id(3)] string? CausationId = null);

[GenerateSerializer, Alias("storage.publisher-mark")]
internal sealed record PublisherMark([property: Id(0)] string Publisher, [property: Id(1)] long Floor, [property: Id(2)] long Last, [property: Id(3)] long LastPosition = 0);

[GenerateSerializer, Alias("storage.brain-entry")]
internal sealed record BrainEntry(
    [property: Id(0)] long Sequence,
    [property: Id(1)] string GrainId,
    [property: Id(2)] string StateName,
    [property: Id(3)] BrainRecordChange Change,
    [property: Id(4)] byte[] Record,
    [property: Id(5)] string Publisher,
    [property: Id(6)] JournaledSignalPayload[] Signals,
    [property: Id(7)] long FirstSignal,
    [property: Id(8)] long FirstPosition,
    [property: Id(9)] long AtUnixMs,
    [property: Id(10)] string? SideStateName = null,
    [property: Id(11)] byte[]? SideRecord = null,
    [property: Id(12)] string? RecordType = null);

internal sealed record BrainSideWrite(string StateName, long? ExpectedETag, byte[] Record);

[GenerateSerializer, Alias("storage.brain-snapshot")]
internal sealed record BrainSnapshot(
    [property: Id(0)] long Sequence,
    [property: Id(1)] long Position,
    [property: Id(2)] Dictionary<string, Dictionary<string, BrainRecord>> Records,
    [property: Id(3)] BrainEntry[] Signals,
    [property: Id(4)] PublisherMark[] Publishers);

internal sealed record StoredSignal(string Publisher, long Sequence, long Position, long AtUnixMs, JournaledSignalPayload Payload);

internal sealed record StoredSlice(long Floor, long Last, StoredSignal[] Held);
