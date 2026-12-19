using System.Text.Json;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace IntoChat.OS.Sandbox.DevBox;

internal sealed class OtlpReceiver(TimeProvider clock, ILogger logger) : IAsyncDisposable
{
    private const int MaxStoredSpans = 500;
    private const int MaxStoredLogs = 1000;

    private readonly Lock _gate = new();
    private readonly Queue<DevBoxAspireSpan> _spans = new();
    private readonly Queue<DevBoxAspireLogLine> _logs = new();
    private WebApplication? _app;
    private int _droppedProtobuf;

    public string Endpoint { get; private set; } = string.Empty;

    public async Task StartAsync(CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.MapPost("/v1/traces", HandleTracesAsync);
        app.MapPost("/v1/logs", HandleLogsAsync);
        await app.StartAsync(ct).ConfigureAwait(false);
        _app = app;
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
        Endpoint = addresses?.FirstOrDefault() ?? throw new InvalidOperationException("OTLP receiver failed to bind a local loopback port.");
    }

    public DevBoxAspireSpan[] SnapshotSpans(int limit, bool errorsOnly)
    {
        var clamped = Math.Clamp(limit, 1, MaxStoredSpans);
        lock (_gate)
        {
            return [.. _spans.Where(s => !errorsOnly || s.IsError).TakeLast(clamped)];
        }
    }

    public DevBoxAspireLogLine[] SnapshotLogs(string? resource, int tail)
    {
        var clamped = Math.Clamp(tail, 1, MaxStoredLogs);
        lock (_gate)
        {
            return [.. _logs
                .Where(l => string.IsNullOrWhiteSpace(resource) || string.Equals(l.Resource, resource, StringComparison.OrdinalIgnoreCase))
                .TakeLast(clamped)];
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await _app.DisposeAsync().ConfigureAwait(false);
            _app = null;
        }
    }

    private async Task<IResult> HandleTracesAsync(HttpRequest req, CancellationToken ct)
    {
        if (IsProtobuf(req.ContentType))
        {
            RecordProtobufRejection("traces", req.ContentType!);
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        try
        {
            var payload = await JsonSerializer.DeserializeAsync(req.Body, OtlpJsonContext.Default.OtlpTraceExportRequest, ct).ConfigureAwait(false);
            if (payload?.ResourceSpans is { } rs)
            {
                IngestTraces(rs);
            }

            return Results.Ok();
        }
        catch (JsonException ex)
        {
            logger.LogWarning("Rejected malformed OTLP trace payload: {Message}", ex.Message);
            return Results.Json(new SandboxErrorResponse("malformed telemetry"), SandboxHostJsonContext.Default.SandboxErrorResponse, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private async Task<IResult> HandleLogsAsync(HttpRequest req, CancellationToken ct)
    {
        if (IsProtobuf(req.ContentType))
        {
            RecordProtobufRejection("logs", req.ContentType!);
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        try
        {
            var payload = await JsonSerializer.DeserializeAsync(req.Body, OtlpJsonContext.Default.OtlpLogsExportRequest, ct).ConfigureAwait(false);
            if (payload?.ResourceLogs is { } rl)
            {
                IngestLogs(rl);
            }

            return Results.Ok();
        }
        catch (JsonException ex)
        {
            logger.LogWarning("Rejected malformed OTLP log payload: {Message}", ex.Message);
            return Results.Json(new SandboxErrorResponse("malformed telemetry"), SandboxHostJsonContext.Default.SandboxErrorResponse, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private void IngestTraces(OtlpResourceSpans[] resourceSpans)
    {
        foreach (var rs in resourceSpans)
        {
            var serviceName = ExtractServiceName(rs.Resource);
            foreach (var ss in rs.ScopeSpans ?? [])
            {
                foreach (var span in ss.Spans ?? [])
                {
                    EnqueueSpan(BuildSpan(serviceName, span));
                }
            }
        }
    }

    private void IngestLogs(OtlpResourceLogs[] resourceLogs)
    {
        foreach (var rl in resourceLogs)
        {
            var serviceName = ExtractServiceName(rl.Resource);
            foreach (var sl in rl.ScopeLogs ?? [])
            {
                foreach (var rec in sl.LogRecords ?? [])
                {
                    var ts = rec.TimeUnixNano > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(rec.TimeUnixNano / 1_000_000) : clock.GetUtcNow();
                    EnqueueLog(new DevBoxAspireLogLine(ts, serviceName, rec.SeverityText ?? "INFO", rec.Body?.StringValue ?? string.Empty));
                }
            }
        }
    }

    private DevBoxAspireSpan BuildSpan(string serviceName, OtlpSpan span)
    {
        var startUtc = span.StartTimeUnixNano > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(span.StartTimeUnixNano / 1_000_000) : clock.GetUtcNow();
        var durationMs = span.EndTimeUnixNano > span.StartTimeUnixNano ? (span.EndTimeUnixNano - span.StartTimeUnixNano) / 1_000_000.0 : 0.0;
        var statusCode = span.Status?.Code ?? "Unset";
        var httpStatus = ExtractHttpStatus(span.Attributes);
        var isError = statusCode.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || statusCode == "2" || httpStatus >= 500;
        return new DevBoxAspireSpan(span.TraceId ?? string.Empty, span.SpanId ?? string.Empty, span.ParentSpanId, serviceName, span.Name ?? string.Empty, span.Kind ?? "Internal", startUtc, durationMs, statusCode, span.Status?.Message, httpStatus, isError);
    }

    private void EnqueueSpan(DevBoxAspireSpan entry)
    {
        lock (_gate)
        {
            _spans.Enqueue(entry);
            while (_spans.Count > MaxStoredSpans)
            {
                _spans.Dequeue();
            }
        }
    }

    private void EnqueueLog(DevBoxAspireLogLine entry)
    {
        lock (_gate)
        {
            _logs.Enqueue(entry);
            while (_logs.Count > MaxStoredLogs)
            {
                _logs.Dequeue();
            }
        }
    }

    private void RecordProtobufRejection(string kind, string contentType)
    {
        if (Interlocked.Increment(ref _droppedProtobuf) == 1)
        {
            logger.LogWarning("Rejected protobuf OTLP {Kind} payload ({ContentType}); expected application/json.", kind, contentType);
        }
    }

    private static bool IsProtobuf(string? contentType)
        => !string.IsNullOrWhiteSpace(contentType)
            && (contentType.Contains("protobuf", StringComparison.OrdinalIgnoreCase)
                || contentType.Contains("octet-stream", StringComparison.OrdinalIgnoreCase));

    private static string ExtractServiceName(OtlpResource? resource)
        => resource?.Attributes?.FirstOrDefault(static a => string.Equals(a.Key, "service.name", StringComparison.Ordinal))?.Value?.StringValue
            ?? "unknown";

    private static int? ExtractHttpStatus(OtlpKeyValue[]? attributes)
        => attributes?.FirstOrDefault(static a => a.Key is "http.response.status_code" or "http.status_code")?.Value?.IntValue;
}
