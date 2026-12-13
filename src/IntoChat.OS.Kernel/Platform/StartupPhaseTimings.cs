using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Platform;

/// <summary>
/// Records monotonic wall-clock durations across the Kernel's cold-start sequence:
/// <c>Configuration</c> -> <c>OrleansSiloStart</c> -> <c>CustodyValidate</c> -> <c>KestrelBound</c>.
/// </summary>
public sealed class StartupPhaseTimings
{
    private readonly long _processStartTimestamp;
    private long _configurationCompletedTimestamp;
    private long _custodyValidatedTimestamp;
    private long _siloStartedTimestamp;
    private long _kestrelBoundTimestamp;

    public StartupPhaseTimings()
        : this(Stopwatch.GetTimestamp())
    {
    }

    internal StartupPhaseTimings(long processStartTimestamp)
    {
        _processStartTimestamp = processStartTimestamp;
    }

    public void MarkConfigurationCompleted()
        => Interlocked.CompareExchange(ref _configurationCompletedTimestamp, Stopwatch.GetTimestamp(), 0);

    public void MarkCustodyValidated()
        => Interlocked.CompareExchange(ref _custodyValidatedTimestamp, Stopwatch.GetTimestamp(), 0);

    public void MarkSiloStarted()
        => Interlocked.CompareExchange(ref _siloStartedTimestamp, Stopwatch.GetTimestamp(), 0);

    public void MarkKestrelBound()
        => Interlocked.CompareExchange(ref _kestrelBoundTimestamp, Stopwatch.GetTimestamp(), 0);

    public bool IsCustodyValidated => Volatile.Read(ref _custodyValidatedTimestamp) != 0;

    public bool IsKestrelBound => Volatile.Read(ref _kestrelBoundTimestamp) != 0;

    public StartupPhaseTimingSnapshot CaptureSnapshot()
    {
        var configEnd = Volatile.Read(ref _configurationCompletedTimestamp);
        var custodyEnd = Volatile.Read(ref _custodyValidatedTimestamp);
        var siloEnd = Volatile.Read(ref _siloStartedTimestamp);
        var kestrelEnd = Volatile.Read(ref _kestrelBoundTimestamp);
        var now = Stopwatch.GetTimestamp();

        var effectiveEnd = kestrelEnd != 0 ? kestrelEnd : now;
        return new StartupPhaseTimingSnapshot(
            ConfigurationMs: ElapsedMs(_processStartTimestamp, configEnd != 0 ? configEnd : effectiveEnd),
            OrleansSiloStartMs: configEnd != 0 && siloEnd != 0 ? ElapsedMs(configEnd, siloEnd) : 0,
            CustodyValidateMs: configEnd != 0 && custodyEnd != 0 ? ElapsedMs(configEnd, custodyEnd) : 0,
            KestrelBoundMs: ElapsedMs(_processStartTimestamp, effectiveEnd),
            IsDynamicCodeSupported: System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported);
    }

    private static double ElapsedMs(long start, long end)
        => end <= start ? 0 : Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;
}

public sealed record StartupPhaseTimingSnapshot(
    double ConfigurationMs,
    double OrleansSiloStartMs,
    double CustodyValidateMs,
    double KestrelBoundMs,
    bool IsDynamicCodeSupported);

internal sealed partial class StartupPhaseTimingsHostedService(
    StartupPhaseTimings timings,
    IHostApplicationLifetime lifetime,
    ILogger<StartupPhaseTimingsHostedService> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        timings.MarkSiloStarted();
        lifetime.ApplicationStarted.Register(() =>
        {
            timings.MarkKestrelBound();
            var snap = timings.CaptureSnapshot();
            LogStartupTimings(
                logger,
                snap.ConfigurationMs,
                snap.OrleansSiloStartMs,
                snap.CustodyValidateMs,
                snap.KestrelBoundMs,
                snap.IsDynamicCodeSupported);
        });
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(
        EventId = 8601,
        Level = LogLevel.Information,
        Message = "Kernel startup phase timings: Configuration={ConfigurationMs:F1}ms, OrleansSiloStart={OrleansSiloStartMs:F1}ms, CustodyValidate={CustodyValidateMs:F1}ms, TotalReady={TotalReadyMs:F1}ms (DynamicCodeSupported={DynamicCodeSupported})")]
    private static partial void LogStartupTimings(
        ILogger logger,
        double configurationMs,
        double orleansSiloStartMs,
        double custodyValidateMs,
        double totalReadyMs,
        bool dynamicCodeSupported);
}
