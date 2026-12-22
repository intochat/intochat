using IntoChat.OS.Contracts;

namespace IntoChat.OS.Modules.Apps.Trace;

public sealed record TraceEntry(string Publisher, long Sequence, string Signal, DateTimeOffset At, string? TraceId, string? CausationId, string Payload);

public sealed record TracePage(TraceEntry[] Entries);

[NeuronAlias("trace.reader"), DefaultNeuronType("trace.reader"), DefaultNeuronKey(DefaultKey)]
public interface ITraceReader
{
    const string DefaultKey = "trace/reader";

    static DigitalBrain.NeuronId Key(string brain) => new(new DigitalBrain.BrainId(brain), "trace.reader", DefaultKey);

    [IntoChat.OS.Contracts.ReadOnlyCall]
    Task<TracePage> ReadTrace(string traceId, long since, int limit);
}
