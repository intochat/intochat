using Orleans.Concurrency;
using IntoChat.Contracts;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Tools.Diagnostics;

public sealed record TraceEntry(string Publisher, long Sequence, string Signal, DateTimeOffset At, string? TraceId, string? CausationId, string Payload);

public sealed record TracePage(TraceEntry[] Entries);

[NeuronAlias("trace.reader"), DefaultNeuronType("trace.reader"), DefaultNeuronKey(DefaultKey)]
public interface ITraceReader
{
    const string DefaultKey = "trace/reader";

    static DigitalBrain.NeuronId Key(string brain) => new(new DigitalBrain.BrainId(brain), "trace.reader", DefaultKey);

    [ReadOnly]
    Task<TracePage> ReadTrace(string traceId, long since, int limit);
}
