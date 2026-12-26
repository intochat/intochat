using Orleans.Concurrency;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Cloud.DevBox;

[Signal("devbox.aspire.lifecycle-changed")]
public sealed record AspireHostLifecycleChanged(
    string DevBoxKey,
    string? WorktreeId,
    bool Running,
    string? AppHostPath,
    string? LastError,
    DateTimeOffset ObservedAt) : Signal;

[Signal("devbox.aspire.resource-state-changed")]
public sealed record AspireResourceStateChanged(
    string DevBoxKey,
    string? WorktreeId,
    string ResourceName,
    string State,
    string? EndpointUrl,
    DateTimeOffset ObservedAt) : Signal;

[Signal("devbox.aspire.span-errored")]
public sealed record AspireSpanErrored(
    string DevBoxKey,
    string? WorktreeId,
    string TraceId,
    string SpanId,
    string ServiceName,
    string SpanName,
    int? HttpStatusCode,
    string? ErrorMessage,
    DateTimeOffset ObservedAt) : Signal;

[NeuronAlias("devbox.aspire"), DefaultNeuronType("devbox.aspire")]
public interface IAspireHost
{
    Task<DevBoxAspireStatus> Start(string? appHostRelativePath = null, string[]? extraArgs = null, CancellationToken ct = default);
    Task<DevBoxAspireStatus> Stop(CancellationToken ct = default);
    [ReadOnly] Task<DevBoxAspireResource[]> Resources(CancellationToken ct = default);
    [ReadOnly] Task<DevBoxAspireSpan[]> Traces(int limit = 100, bool errorsOnly = false, CancellationToken ct = default);
    [ReadOnly] Task<DevBoxAspireLogLine[]> Logs(string? resource = null, int tail = 200, CancellationToken ct = default);
}
