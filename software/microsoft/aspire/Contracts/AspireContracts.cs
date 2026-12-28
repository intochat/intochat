using Orleans.Concurrency;

namespace Microsoft.Software.Aspire.Contracts;

public sealed class AspireOptions
{
    public string? AppHostDirectory { get; set; }
    public int PollIntervalSeconds { get; set; } = 15;
}

[Signal("aspire.exception.detected")]
[GenerateSerializer, Immutable, Alias("aspire.signal.exception-detected")]
public sealed record AspireExceptionDetected(
    [property: Id(0)] string Resource,
    [property: Id(1)] string Severity,
    [property: Id(2)] string Message,
    [property: Id(3)] string? TraceId = null) : Signal;

[Signal("aspire.resource.unhealthy")]
[GenerateSerializer, Immutable, Alias("aspire.signal.resource-unhealthy")]
public sealed record AspireResourceUnhealthy(
    [property: Id(0)] string Resource,
    [property: Id(1)] string State,
    [property: Id(2)] string? Health = null) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IAspireMonitor : INeuron
{
    const string TypeName = "aspire.monitor";
    const string DefaultKey = "default";

    Task StartMonitoringAsync(TimeSpan? interval = null, CancellationToken ct = default);

    Task StopMonitoringAsync(CancellationToken ct = default);

    Task<int> PollNowAsync(CancellationToken ct = default);

    [ReadOnly]
    Task<bool> IsMonitoringAsync(CancellationToken ct = default);
}
