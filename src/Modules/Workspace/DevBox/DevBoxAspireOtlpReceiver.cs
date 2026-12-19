using System.Globalization;
using System.Text.Json;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class DevBoxAspireOtlpReceiver(TimeProvider clock, ILogger logger) : IAsyncDisposable
{
    public const int MaxStoredSpans = 500;
    public const int MaxStoredLogs = 1000;

    private readonly object _gate = new();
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
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        Endpoint = addresses?.Addresses.FirstOrDefault() ?? "http://127.0.0.1:4318";
        _app = app;
    }

    private async Task<IResult> HandleTracesAsync(HttpRequest req, CancellationToken reqCt)
    {
        if (req.ContentType?.Contains("protobuf", StringComparison.OrdinalIgnoreCase) == true)
        {
            RecordProtobufRejection("traces", req.ContentType);
            return Results.StatusCode(415);
        }
        try
        {
            var payload = await JsonSerializer.DeserializeAsync(req.Body, WorkspaceJsonContext.Default.OtlpTracesRequestWire, reqCt).ConfigureAwait(false);
            if (payload is not null) { IngestTraces(payload); }
            return Results.Ok();
        }
        catch (JsonException ex)
        {
            logger.LogWarning("Rejected malformed OTLP trace payload: {Message}", ex.Message);
            return Results.Json(new OtlpErrorWire("malformed telemetry"), WorkspaceJsonContext.Default.OtlpErrorWire, statusCode: 400);
        }
    }

    private async Task<IResult> HandleLogsAsync(HttpRequest req, CancellationToken reqCt)
    {
        if (req.ContentType?.Contains("protobuf", StringComparison.OrdinalIgnoreCase) == true)
        {
            RecordProtobufRejection("logs", req.ContentType);
            return Results.StatusCode(415);
        }
        try
        {
            var payload = await JsonSerializer.DeserializeAsync(req.Body, WorkspaceJsonContext.Default.OtlpLogsRequestWire, reqCt).ConfigureAwait(false);
            if (payload is not null) { IngestLogs(payload); }
            return Results.Ok();
        }
        catch (JsonException ex)
        {
            logger.LogWarning("Rejected malformed OTLP log payload: {Message}", ex.Message);
            return Results.Json(new OtlpErrorWire("malformed telemetry"), WorkspaceJsonContext.Default.OtlpErrorWire, statusCode: 400);
        }
    }

    public DevBoxAspireSpan[] SnapshotSpans(int limit, bool errorsOnly)
    {
        var clamped = Math.Clamp(limit, 1, MaxStoredSpans);
        lock (_gate) { return [.. _spans.Where(s => !errorsOnly || s.IsError).TakeLast(clamped)]; }
    }

    public DevBoxAspireLogLine[] SnapshotLogs(string? resource, int tail)
    {
        var clamped = Math.Clamp(tail, 1, MaxStoredLogs);
        lock (_gate)
        {
            return [.. _logs.Where(l => string.IsNullOrWhiteSpace(resource) || string.Equals(l.Resource, resource, StringComparison.OrdinalIgnoreCase)).TakeLast(clamped)];
        }
    }

    private void IngestTraces(OtlpTracesRequestWire payload)
    {
        foreach (var rs in payload.ResourceSpans ?? [])
        {
            var serviceName = ExtractServiceName(rs.Resource);
            foreach (var ss in rs.ScopeSpans ?? [])
            {
                foreach (var span in ss.Spans ?? []) { AddSpan(serviceName, span); }
            }
        }
    }

    private void AddSpan(string serviceName, OtlpSpanWire span)
    {
        var startNs = ParseNano(span.StartTimeUnixNano);
        var endNs = ParseNano(span.EndTimeUnixNano);
        var startUtc = startNs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(startNs / 1_000_000) : clock.GetUtcNow();
        var durationMs = endNs > startNs ? (endNs - startNs) / 1_000_000.0 : 0.0;
        var statusCode = span.Status?.ResolveCode() ?? "Unset";
        var httpStatus = ExtractHttpStatusCode(span.Attributes);
        var isError = statusCode.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || statusCode == "2" || httpStatus >= 500;
        var item = new DevBoxAspireSpan(span.TraceId ?? string.Empty, span.SpanId ?? string.Empty, span.ParentSpanId,
            serviceName, span.Name ?? string.Empty, ResolveKind(span.Kind), startUtc, durationMs, statusCode, span.Status?.Message, httpStatus, isError);
        lock (_gate)
        {
            _spans.Enqueue(item);
            while (_spans.Count > MaxStoredSpans) { _spans.Dequeue(); }
        }
    }

    private void IngestLogs(OtlpLogsRequestWire payload)
    {
        foreach (var rl in payload.ResourceLogs ?? [])
        {
            var serviceName = ExtractServiceName(rl.Resource);
            foreach (var sl in rl.ScopeLogs ?? [])
            {
                foreach (var rec in sl.LogRecords ?? []) { AddLogRecord(serviceName, rec); }
            }
        }
    }

    private void AddLogRecord(string serviceName, OtlpLogRecordWire rec)
    {
        var ns = ParseNano(rec.TimeUnixNano);
        var ts = ns > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ns / 1_000_000) : clock.GetUtcNow();
        var body = ExtractLogBody(rec.Body);
        lock (_gate)
        {
            _logs.Enqueue(new DevBoxAspireLogLine(ts, serviceName, rec.SeverityText ?? "INFO", body));
            while (_logs.Count > MaxStoredLogs) { _logs.Dequeue(); }
        }
    }

    private void RecordProtobufRejection(string signal, string? contentType)
    {
        var safeContentType = (contentType ?? string.Empty).Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        var dropped = Interlocked.Increment(ref _droppedProtobuf);
        if (dropped == 1)
        {
            logger.LogWarning("OTLP {Signal} receiver rejected protobuf payload ({ContentType}); only JSON is ingested. {Dropped} dropped.", signal, safeContentType, dropped);
        }
    }

    private static string ExtractServiceName(OtlpResourceWire? resource)
    {
        foreach (var attr in resource?.Attributes ?? [])
        {
            if (string.Equals(attr.Key, "service.name", StringComparison.Ordinal) && attr.Value?.StringValue is { Length: > 0 } name)
            {
                return name;
            }
        }
        return "unknown";
    }

    private static int? ExtractHttpStatusCode(OtlpKeyValueWire[]? attributes)
    {
        foreach (var attr in attributes ?? [])
        {
            if (attr.Key is "http.response.status_code" or "http.status_code" && attr.Value?.AsInt32() is { } code) { return code; }
        }
        return null;
    }

    private static string ResolveKind(JsonElement? kind)
    {
        if (kind is not { } elem) { return "Internal"; }
        return elem.ValueKind == JsonValueKind.String ? (elem.GetString() ?? "Internal") : elem.ToString();
    }

    private static string ExtractLogBody(JsonElement? body)
    {
        if (body is not { } elem) { return string.Empty; }
        if (elem.ValueKind == JsonValueKind.Object && elem.TryGetProperty("stringValue", out var sv) && sv.ValueKind == JsonValueKind.String)
        {
            return sv.GetString() ?? string.Empty;
        }
        return elem.ValueKind == JsonValueKind.String ? (elem.GetString() ?? string.Empty) : elem.ToString();
    }

    private static long ParseNano(JsonElement? elem)
    {
        if (elem is not { } p) { return 0; }
        return p.ValueKind switch
        {
            JsonValueKind.Number when p.TryGetInt64(out var v) => v,
            JsonValueKind.String when long.TryParse(p.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) => v,
            _ => 0,
        };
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
}
