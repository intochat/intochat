using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.Apps.DevBox;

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

[GenerateSerializer, Alias("devbox.aspire.resource")]
public sealed record DevBoxAspireResource(
    [property: Id(0)] string Name,
    [property: Id(1)] string Kind,
    [property: Id(2)] string State,
    [property: Id(3)] string[] Endpoints,
    [property: Id(4)] string? PreviewUrl = null,
    [property: Id(5)] int? ProcessId = null)
{
    public DevBoxAspireResource() : this("", "project", "Unknown", [], null, null) { }
}

[GenerateSerializer, Alias("devbox.aspire.span")]
public sealed record DevBoxAspireSpan(
    [property: Id(0)] string TraceId,
    [property: Id(1)] string SpanId,
    [property: Id(2)] string? ParentSpanId,
    [property: Id(3)] string ServiceName,
    [property: Id(4)] string Name,
    [property: Id(5)] string Kind,
    [property: Id(6)] DateTimeOffset StartTimeUtc,
    [property: Id(7)] double DurationMs,
    [property: Id(8)] string StatusCode,
    [property: Id(9)] string? StatusMessage,
    [property: Id(10)] int? HttpStatusCode,
    [property: Id(11)] bool IsError)
{
    public DevBoxAspireSpan() : this("", "", null, "", "", "Internal", DateTimeOffset.MinValue, 0, "Unset", null, null, false) { }
}

[GenerateSerializer, Alias("devbox.aspire.log-line")]
public sealed record DevBoxAspireLogLine(
    [property: Id(0)] DateTimeOffset Timestamp,
    [property: Id(1)] string Resource,
    [property: Id(2)] string Stream,
    [property: Id(3)] string Message)
{
    public DevBoxAspireLogLine() : this(DateTimeOffset.MinValue, "", "stdout", "") { }
}

[GenerateSerializer, Alias("devbox.aspire.status")]
public sealed record DevBoxAspireStatus(
    [property: Id(0)] bool Running,
    [property: Id(1)] string? AppHostPath,
    [property: Id(2)] string? OtlpEndpoint,
    [property: Id(3)] string? PreviewBaseUrl,
    [property: Id(4)] DevBoxAspireResource[] Resources,
    [property: Id(5)] int ErrorSpanCount,
    [property: Id(6)] string? LastError,
    [property: Id(7)] DateTimeOffset UpdatedAt)
{
    public DevBoxAspireStatus() : this(false, null, null, null, [], 0, null, DateTimeOffset.MinValue) { }
}

[NeuronAlias("devbox.aspire"), DefaultNeuronType("devbox.aspire")]
public interface IAspireHost
{
    Task<DevBoxAspireStatus> Start(string? appHostRelativePath = null, string[]? extraArgs = null, CancellationToken ct = default);
    Task<DevBoxAspireStatus> Stop(CancellationToken ct = default);
    [Orleans.Concurrency.ReadOnly] Task<DevBoxAspireResource[]> Resources(CancellationToken ct = default);
    [Orleans.Concurrency.ReadOnly] Task<DevBoxAspireSpan[]> Traces(int limit = 100, bool errorsOnly = false, CancellationToken ct = default);
    [Orleans.Concurrency.ReadOnly] Task<DevBoxAspireLogLine[]> Logs(string? resource = null, int tail = 200, CancellationToken ct = default);
}
