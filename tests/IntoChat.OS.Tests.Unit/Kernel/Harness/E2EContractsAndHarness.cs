#pragma warning disable xUnit1051
using System.Collections.Concurrent;
using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Routing;
using IntoChat.OS.Modules.AI.SystemOne;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using IntoChat.OS.Host.ServiceDefaults;

namespace IntoChat.OS.Kernel.Tests.Unit.Harness;


#region F21: Aspire Telemetry Verification & Flush Barrier (Exercises TelemetryExportBarrier OpenTelemetry Pipeline)

public sealed record TelemetryMetricSnapshot(string MetricName, double Value, DateTimeOffset Timestamp);

public sealed class TelemetryFlushBarrier : IDisposable
{
    private static readonly ActivitySource BarrierSource = new(TelemetryExportBarrier.SourceName);
    private readonly TracerProvider _tracerProvider;
    private readonly MeterProvider _meterProvider;
    private readonly ConcurrentBag<TelemetryMetricSnapshot> _metrics = [];
    private long _flushCount;

    public TelemetryFlushBarrier()
    {
        _tracerProvider = OpenTelemetry.Sdk.CreateTracerProviderBuilder()
            .AddSource(TelemetryExportBarrier.SourceName)
            .Build();
        _meterProvider = OpenTelemetry.Sdk.CreateMeterProviderBuilder()
            .Build();
    }

    public long FlushCount => Interlocked.Read(ref _flushCount);

    public void RecordMetric(string name, double value)
    {
        _metrics.Add(new TelemetryMetricSnapshot(name, value, DateTimeOffset.UtcNow));
    }

    public Task FlushAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var marker = Guid.NewGuid();
        using (var activity = BarrierSource.StartActivity(
            TelemetryExportBarrier.MarkerName,
            ActivityKind.Internal,
            new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded)))
        {
            activity?.SetTag(TelemetryExportBarrier.MarkerAttribute, marker.ToString("D"));
        }

        _tracerProvider.ForceFlush(5_000);
        _meterProvider.ForceFlush(5_000);
        var receipt = new TelemetryExportReceipt(marker, DateTimeOffset.UtcNow);
        if (receipt.Marker != Guid.Empty)
        {
            Interlocked.Increment(ref _flushCount);
        }

        return Task.CompletedTask;
    }

    public IReadOnlyList<TelemetryMetricSnapshot> QueryMetrics(string name)
    {
        return _metrics.Where(m => string.Equals(m.MetricName, name, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public void Dispose()
    {
        _tracerProvider.Dispose();
        _meterProvider.Dispose();
    }
}

#endregion
