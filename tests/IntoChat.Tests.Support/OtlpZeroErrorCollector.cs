using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using IntoChat.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Tests.Support;

public sealed class OtlpZeroErrorCollector : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<string> _errorLogs = new();
    private readonly ConcurrentQueue<string> _errorSpans = new();
    private int _totalLogs;
    private int _totalSpans;
    private int _totalBatches;
    private int _inFlightRequests;
    private long _lastActivityTimestamp;

    private OtlpZeroErrorCollector(WebApplication app, Uri endpoint)
    {
        _app = app;
        Endpoint = endpoint;
        _lastActivityTimestamp = Stopwatch.GetTimestamp();
    }

    public Uri Endpoint { get; }

    public int TotalLogRecordsReceived => Volatile.Read(ref _totalLogs);

    public int TotalSpansReceived => Volatile.Read(ref _totalSpans);

    public int TotalBatchesReceived => Volatile.Read(ref _totalBatches);

    public int InFlightRequests => Volatile.Read(ref _inFlightRequests);

    public IReadOnlyList<string> ErrorLogs => [.. _errorLogs];

    public IReadOnlyList<string> ErrorSpans => [.. _errorSpans];

    public void Reset()
    {
        while (_errorLogs.TryDequeue(out _)) { }
        while (_errorSpans.TryDequeue(out _)) { }
    }

    public static async Task<OtlpZeroErrorCollector> StartAsync(CancellationToken ct = default)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        OtlpZeroErrorCollector? collector = null;

        app.MapPost("/v1/logs", async (HttpRequest request) =>
        {
            if (collector is { } current)
            {
                current.BeginRequest();
                try
                {
                    using var ms = new MemoryStream();
                    await request.Body.CopyToAsync(ms, request.HttpContext.RequestAborted);
                    current.IngestLogsProtobuf(ms.ToArray());
                }
                finally
                {
                    current.EndRequest();
                }
            }

            return Results.Ok();
        });

        app.MapPost("/v1/traces", async (HttpRequest request) =>
        {
            if (collector is { } current)
            {
                current.BeginRequest();
                try
                {
                    using var ms = new MemoryStream();
                    await request.Body.CopyToAsync(ms, request.HttpContext.RequestAborted);
                    current.IngestTracesProtobuf(ms.ToArray());
                }
                finally
                {
                    current.EndRequest();
                }
            }

            return Results.Ok();
        });

        app.MapPost("/v1/metrics", () => Results.Ok());

        await app.StartAsync(ct);
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault()
            ?? throw new InvalidOperationException("OtlpZeroErrorCollector did not bind an address.");

        collector = new OtlpZeroErrorCollector(app, new Uri(address));
        return collector;
    }

    /// <summary>
    /// Gracefully shuts down <paramref name="kernel"/> so its OpenTelemetry SDK flushes all buffered
    /// spans and logs, then waits until all in-flight OTLP ingest requests have completed.
    /// </summary>
    public async Task WaitForDrainAsync(
        KernelProcessHarness kernel,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        await kernel.ShutdownAsync(ct).ConfigureAwait(false);
        await AsyncWait.EventuallyAsync(
            () => InFlightRequests == 0,
            timeout: timeout ?? TimeSpan.FromSeconds(5),
            pollInterval: TimeSpan.FromMilliseconds(15),
            message: "OTLP collector still had in-flight requests after kernel shutdown.",
            description: $"inFlight={InFlightRequests}, batches={TotalBatchesReceived}",
            ct: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits until no OTLP ingest requests are in flight and no new batches arrive for
    /// <paramref name="quietPeriod"/> (default 350ms, exceeding the 200ms OTLP batch schedule delay).
    /// </summary>
    public Task WaitForDrainAsync(
        TimeSpan? quietPeriod = null,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        var effectiveQuiet = quietPeriod ?? TimeSpan.FromMilliseconds(350);
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(5);
        var waitStarted = Stopwatch.GetTimestamp();

        return AsyncWait.EventuallyAsync(
            () =>
            {
                if (InFlightRequests != 0)
                {
                    return false;
                }

                var lastActivity = Volatile.Read(ref _lastActivityTimestamp);
                var reference = Math.Max(waitStarted, lastActivity);
                return Stopwatch.GetElapsedTime(reference) >= effectiveQuiet;
            },
            timeout: effectiveTimeout,
            pollInterval: TimeSpan.FromMilliseconds(20),
            message: "OTLP collector did not reach a quiet drain state before timeout.",
            description: $"quietPeriod={effectiveQuiet.TotalMilliseconds:F0}ms",
            ct: ct);
    }

    private void BeginRequest()
    {
        Interlocked.Increment(ref _inFlightRequests);
        Volatile.Write(ref _lastActivityTimestamp, Stopwatch.GetTimestamp());
    }

    private void EndRequest()
    {
        Interlocked.Increment(ref _totalBatches);
        Volatile.Write(ref _lastActivityTimestamp, Stopwatch.GetTimestamp());
        Interlocked.Decrement(ref _inFlightRequests);
    }

    public void AssertZeroErrors(string? kernelDiagnostics = null, bool includeClientSpans = true)
    {
        var logs = ErrorLogs;
        var spans = includeClientSpans
            ? ErrorSpans
            : ErrorSpans.Where(static s => !s.StartsWith("[CLIENT] ", StringComparison.Ordinal)).ToArray();
        if (logs.Count == 0 && spans.Count == 0)
        {
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"OTLP Zero-Error Gate failed: {logs.Count} error log(s), {spans.Count} error span(s) (received {_totalLogs} logs, {_totalSpans} spans).");
        foreach (var log in logs.Take(20)) { sb.AppendLine($"  [OTLP LOG ERROR] {log}"); }
        foreach (var span in spans.Take(20)) { sb.AppendLine($"  [OTLP SPAN ERROR] {span}"); }
        if (!string.IsNullOrWhiteSpace(kernelDiagnostics))
        {
            sb.AppendLine(kernelDiagnostics);
        }

        throw new InvalidOperationException(sb.ToString());
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private void IngestLogsProtobuf(ReadOnlySpan<byte> payload)
    {
        foreach (var resourceLogs in ReadLengthDelimited(payload, fieldNumber: 1))
        {
            foreach (var scopeLogs in ReadLengthDelimited(resourceLogs, fieldNumber: 2))
            {
                foreach (var logRecord in ReadLengthDelimited(scopeLogs, fieldNumber: 2))
                {
                    Interlocked.Increment(ref _totalLogs);
                    var severity = ReadVarint(logRecord, targetField: 2);
                    if (severity >= 17)
                    {
                        var body = ReadAnyValueString(logRecord, fieldNumber: 5);
                        _errorLogs.Enqueue($"severity={severity}: {body}");
                    }
                }
            }
        }
    }

    private void IngestTracesProtobuf(ReadOnlySpan<byte> payload)
    {
        foreach (var resourceSpans in ReadLengthDelimited(payload, fieldNumber: 1))
        {
            foreach (var scopeSpans in ReadLengthDelimited(resourceSpans, fieldNumber: 2))
            {
                foreach (var span in ReadLengthDelimited(scopeSpans, fieldNumber: 2))
                {
                    Interlocked.Increment(ref _totalSpans);
                    var name = ReadString(span, fieldNumber: 5);
                    var kind = ReadVarint(span, targetField: 6);
                    var kindTag = kind == 3 ? "[CLIENT] " : "[SERVER] ";
                    foreach (var status in ReadLengthDelimited(span, fieldNumber: 15))
                    {
                        var code = ReadVarint(status, targetField: 3);
                        if (code == 2)
                        {
                            var message = ReadString(status, fieldNumber: 2);
                            _errorSpans.Enqueue($"{kindTag}span='{name}' status=ERROR message='{message}'");
                        }
                    }
                }
            }
        }
    }

    private static string ReadAnyValueString(ReadOnlySpan<byte> message, int fieldNumber)
    {
        foreach (var anyValue in ReadLengthDelimited(message, fieldNumber))
        {
            var str = ReadString(anyValue, fieldNumber: 1);
            if (!string.IsNullOrEmpty(str)) { return str; }
        }

        return "(no body)";
    }

    private static string ReadString(ReadOnlySpan<byte> message, int fieldNumber)
    {
        foreach (var slice in ReadLengthDelimited(message, fieldNumber))
        {
            return Encoding.UTF8.GetString(slice);
        }

        return string.Empty;
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> message, int targetField)
    {
        var pos = 0;
        while (pos < message.Length)
        {
            var tag = DecodeVarint(message, ref pos);
            var field = (int)(tag >> 3);
            var wireType = (int)(tag & 0x7);
            if (wireType == 0)
            {
                var value = DecodeVarint(message, ref pos);
                if (field == targetField) { return value; }
            }
            else
            {
                SkipField(message, wireType, ref pos);
            }
        }

        return 0;
    }

    private static List<byte[]> ReadLengthDelimited(ReadOnlySpan<byte> message, int fieldNumber)
    {
        var results = new List<byte[]>();
        var pos = 0;
        while (pos < message.Length)
        {
            var tag = DecodeVarint(message, ref pos);
            var field = (int)(tag >> 3);
            var wireType = (int)(tag & 0x7);
            if (wireType == 2)
            {
                var len = (int)DecodeVarint(message, ref pos);
                if (len < 0 || pos + len > message.Length) { break; }
                if (field == fieldNumber)
                {
                    results.Add(message.Slice(pos, len).ToArray());
                }

                pos += len;
            }
            else
            {
                SkipField(message, wireType, ref pos);
            }
        }

        return results;
    }

    private static ulong DecodeVarint(ReadOnlySpan<byte> data, ref int pos)
    {
        ulong result = 0;
        var shift = 0;
        while (pos < data.Length && shift < 64)
        {
            var b = data[pos++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) { break; }
            shift += 7;
        }

        return result;
    }

    private static void SkipField(ReadOnlySpan<byte> data, int wireType, ref int pos)
    {
        switch (wireType)
        {
            case 0: _ = DecodeVarint(data, ref pos); break;
            case 1: pos += 8; break;
            case 2:
                var len = (int)DecodeVarint(data, ref pos);
                pos += Math.Max(0, len);
                break;
            case 5: pos += 4; break;
            default: pos = data.Length; break;
        }
    }
}
