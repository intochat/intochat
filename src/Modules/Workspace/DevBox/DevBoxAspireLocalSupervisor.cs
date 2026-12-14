using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class DevBoxAspireLocalSupervisor(
    IProcessRunner processes,
    TimeProvider clock,
    ILogger<DevBoxAspireLocalSupervisor> logger) : IAsyncDisposable
{
    private const int MaxStoredSpans = 500;
    private const int MaxStoredLogs = 1000;

    private readonly ConcurrentDictionary<string, LocalSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, RetainedTelemetrySnapshot> _retained = new(StringComparer.OrdinalIgnoreCase);

    private sealed record RetainedTelemetrySnapshot(
        DevBoxAspireResource[] Resources,
        DevBoxAspireSpan[] Spans,
        DevBoxAspireLogLine[] Logs);

    public async Task<DevBoxAspireStatus> StartAsync(
        string sessionKey,
        string worktreeRoot,
        string? appHostRelativePath,
        string[]? extraArgs,
        CancellationToken ct)
    {
        var normalizedRoot = PathConfinement.Normalize(worktreeRoot);
        var appHostPath = ResolveAppHostPath(normalizedRoot, appHostRelativePath);

        if (_sessions.TryRemove(sessionKey, out var previous))
        {
            await previous.DisposeAsync().ConfigureAwait(false);
        }

        var otlp = new LocalOtlpReceiver(clock, logger);
        await otlp.StartAsync(ct).ConfigureAwait(false);

        var runCts = new CancellationTokenSource();
        var session = new LocalSession(sessionKey, normalizedRoot, appHostPath, otlp, runCts, clock, logger);
        _sessions[sessionKey] = session;

        var workDir = Path.GetDirectoryName(appHostPath) ?? normalizedRoot;
        var args = new List<string> { "run", "--project", appHostPath, "--no-launch-profile" };
        if (extraArgs is { Length: > 0 })
        {
            args.AddRange(extraArgs.Where(static a => !string.IsNullOrWhiteSpace(a)));
        }

        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["INTOCHAT_OTLP_HTTP_ENDPOINT"] = otlp.Endpoint,
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = otlp.Endpoint,
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/json",
            ["DOTNET_DASHBOARD_OTLP_ENDPOINT_URL"] = otlp.Endpoint,
            ["DOTNET_DASHBOARD_OTLP_HTTP_ENDPOINT_URL"] = otlp.Endpoint,
            ["ASPIRE_ALLOW_UNSECURED_TRANSPORT"] = "true",
            ["ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS"] = "true",
            ["DOTNET_ENVIRONMENT"] = "Development",
            ["IntoChatOS__Home"] = ":amnesic:",
            ["ASPNETCORE_URLS"] = "http://127.0.0.1:0",
        };

        session.BackgroundTask = Task.Run(async () =>
        {
            try
            {
                var result = await processes.RunAsync("dotnet", [.. args], workDir, env, runCts.Token).ConfigureAwait(false);
                session.RecordExit(result.ExitCode, result.Output, result.Error);
            }
            catch (OperationCanceledException)
            {
                session.MarkStopped();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Local Aspire host '{SessionKey}' failed.", sessionKey);
                session.MarkFailed(ex.Message);
            }
        }, CancellationToken.None);

        await Task.Delay(TimeSpan.FromMilliseconds(350), clock, ct).ConfigureAwait(false);
        return session.SnapshotStatus();
    }

    public async Task<DevBoxAspireStatus> StopAsync(string sessionKey)
    {
        if (_sessions.TryRemove(sessionKey, out var session))
        {
            var retainedSnapshot = new RetainedTelemetrySnapshot(
                session.SnapshotResources(),
                session.SnapshotSpans(MaxStoredSpans, errorsOnly: false),
                session.SnapshotLogs(resource: null, MaxStoredLogs));
            _retained[sessionKey] = retainedSnapshot;
            var baseKey = BaseSessionKey(sessionKey);
            if (!string.Equals(baseKey, sessionKey, StringComparison.OrdinalIgnoreCase))
            {
                _retained[baseKey] = retainedSnapshot;
            }

            await session.DisposeAsync().ConfigureAwait(false);
            return session.SnapshotStatus();
        }

        return new DevBoxAspireStatus(
            Running: false,
            AppHostPath: null,
            OtlpEndpoint: null,
            PreviewBaseUrl: null,
            Resources: [],
            ErrorSpanCount: 0,
            LastError: null,
            UpdatedAt: clock.GetUtcNow());
    }

    public DevBoxAspireResource[] GetResources(string sessionKey)
    {
        if (_sessions.TryGetValue(sessionKey, out var session))
        {
            return session.SnapshotResources();
        }

        return LookupRetained(sessionKey)?.Resources ?? [];
    }

    public DevBoxAspireSpan[] GetTraces(string sessionKey, int limit, bool errorsOnly)
    {
        if (_sessions.TryGetValue(sessionKey, out var session))
        {
            return session.SnapshotSpans(limit, errorsOnly);
        }

        var clamped = Math.Clamp(limit, 1, MaxStoredSpans);
        return [.. (LookupRetained(sessionKey)?.Spans ?? []).Where(s => !errorsOnly || s.IsError).TakeLast(clamped)];
    }

    public DevBoxAspireLogLine[] GetLogs(string sessionKey, string? resource, int tail)
    {
        if (_sessions.TryGetValue(sessionKey, out var session))
        {
            return session.SnapshotLogs(resource, tail);
        }

        var clamped = Math.Clamp(tail, 1, MaxStoredLogs);
        return [.. (LookupRetained(sessionKey)?.Logs ?? [])
            .Where(l => string.IsNullOrWhiteSpace(resource) || string.Equals(l.Resource, resource, StringComparison.OrdinalIgnoreCase))
            .TakeLast(clamped)];
    }

    private RetainedTelemetrySnapshot? LookupRetained(string sessionKey)
    {
        if (_retained.TryGetValue(sessionKey, out var exact))
        {
            return exact;
        }

        var baseKey = BaseSessionKey(sessionKey);
        return _retained.TryGetValue(baseKey, out var byBase) ? byBase : null;
    }

    private static string BaseSessionKey(string sessionKey)
    {
        var colon = sessionKey.IndexOf(':');
        return colon > 0 ? sessionKey[..colon] : sessionKey;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var kv in _sessions.ToArray())
        {
            if (_sessions.TryRemove(kv.Key, out var session))
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static string ResolveAppHostPath(string normalizedRoot, string? appHostRelativePath)
    {
        if (!string.IsNullOrWhiteSpace(appHostRelativePath))
        {
            if (!PathConfinement.TryNormalizeRelative(appHostRelativePath, out var clean))
            {
                throw new InvalidOperationException($"AppHost path '{appHostRelativePath}' must be a valid relative path.");
            }

            var resolved = PathConfinement.ResolveUnder(normalizedRoot, clean, refuseLinks: true);
            if (!File.Exists(resolved))
            {
                throw new FileNotFoundException($"AppHost project '{clean}' was not found.", clean);
            }

            return resolved;
        }

        var candidate = Directory.EnumerateFiles(normalizedRoot, "*AppHost*.csproj", SearchOption.AllDirectories)
            .Where(p =>
            {
                var rel = Path.GetRelativePath(normalizedRoot, p).Replace('\\', '/');
                return !rel.StartsWith(".worktrees/", StringComparison.OrdinalIgnoreCase)
                    && !rel.Contains("/.worktrees/", StringComparison.OrdinalIgnoreCase)
                    && !rel.StartsWith("bin/", StringComparison.OrdinalIgnoreCase)
                    && !rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    && !rel.StartsWith("obj/", StringComparison.OrdinalIgnoreCase)
                    && !rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase);
            })
            .OrderBy(static p => p.Length)
            .FirstOrDefault();

        return candidate ?? throw new FileNotFoundException("No *AppHost*.csproj project was found in the workspace.");
    }

    private sealed class LocalSession(
        string sessionKey,
        string worktreeRoot,
        string appHostPath,
        LocalOtlpReceiver otlp,
        CancellationTokenSource runCts,
        TimeProvider clock,
        ILogger logger) : IAsyncDisposable
    {
        private readonly Lock _gate = new();
        private readonly List<DevBoxAspireLogLine> _logs = [];
        private bool _running = true;
        private string? _lastError;
        private DateTimeOffset _updatedAt = clock.GetUtcNow();

        public Task? BackgroundTask { get; set; }

        public void RecordExit(int exitCode, string stdout, string stderr)
        {
            var now = clock.GetUtcNow();
            lock (_gate)
            {
                _running = false;
                _updatedAt = now;
                if (!string.IsNullOrWhiteSpace(stdout))
                {
                    foreach (var line in stdout.Split('\n'))
                    {
                        _logs.Add(new DevBoxAspireLogLine(now, "apphost", "stdout", line.TrimEnd('\r')));
                    }
                }

                if (!string.IsNullOrWhiteSpace(stderr))
                {
                    foreach (var line in stderr.Split('\n'))
                    {
                        _logs.Add(new DevBoxAspireLogLine(now, "apphost", "stderr", line.TrimEnd('\r')));
                    }
                }

                if (exitCode != 0)
                {
                    _lastError = string.IsNullOrWhiteSpace(stderr) ? $"AppHost exited with code {exitCode}." : stderr.Trim();
                }
            }
        }

        public void MarkStopped()
        {
            lock (_gate)
            {
                _running = false;
                _updatedAt = clock.GetUtcNow();
            }
        }

        public void MarkFailed(string message)
        {
            lock (_gate)
            {
                _running = false;
                _lastError = message;
                _updatedAt = clock.GetUtcNow();
            }
        }

        public DevBoxAspireStatus SnapshotStatus()
        {
            var errorSpans = otlp.SnapshotSpans(MaxStoredSpans, errorsOnly: true);
            lock (_gate)
            {
                var relAppHost = Path.GetRelativePath(worktreeRoot, appHostPath).Replace('\\', '/');
                return new DevBoxAspireStatus(
                    Running: _running,
                    AppHostPath: relAppHost,
                    OtlpEndpoint: otlp.Endpoint,
                    PreviewBaseUrl: null,
                    Resources: SnapshotResources(),
                    ErrorSpanCount: errorSpans.Length,
                    LastError: _lastError,
                    UpdatedAt: _updatedAt);
            }
        }

        public DevBoxAspireResource[] SnapshotResources()
        {
            var state = _running ? "Running" : (_lastError is null ? "Stopped" : "Failed");
            var list = new List<DevBoxAspireResource>
            {
                new("apphost", "project", state, []),
            };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "apphost" };

            foreach (var declared in DiscoverDeclaredProjectNames(appHostPath))
            {
                if (seen.Add(declared))
                {
                    list.Add(new DevBoxAspireResource(declared, "project", state, []));
                }
            }

            foreach (var span in otlp.SnapshotSpans(MaxStoredSpans, errorsOnly: false))
            {
                if (!string.IsNullOrWhiteSpace(span.ServiceName)
                    && !string.Equals(span.ServiceName, "unknown", StringComparison.OrdinalIgnoreCase)
                    && seen.Add(span.ServiceName))
                {
                    list.Add(new DevBoxAspireResource(span.ServiceName, "project", state, []));
                }
            }

            return [.. list];
        }

        private IEnumerable<string> DiscoverDeclaredProjectNames(string appHostCsprojPath)
        {
            var names = new List<string>();
            try
            {
                var dir = Path.GetDirectoryName(appHostCsprojPath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                {
                    return names;
                }

                foreach (var csFile in Directory.EnumerateFiles(dir, "*.cs", SearchOption.TopDirectoryOnly))
                {
                    var text = File.ReadAllText(csFile);
                    foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(
                        text,
                        @"\bAdd(?:Dotnet)?Project(?:<[^>]+>)?\s*\(\s*""(?<name>[A-Za-z0-9._-]+)""\s*(?:,\s*""(?<rel>[^""]+)"")?",
                        System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                    {
                        var name = match.Groups["name"].Value.Trim();
                        var rel = match.Groups["rel"].Success ? match.Groups["rel"].Value.Trim() : null;
                        if (!string.IsNullOrEmpty(rel))
                        {
                            var candidate = Path.GetFullPath(Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar)));
                            if (!File.Exists(candidate))
                            {
                                continue;
                            }
                        }

                        if (name.Length > 0)
                        {
                            names.Add(name);
                        }
                    }
                }
            }
            catch (IOException ex)
            {
                logger.LogWarning(ex, "Could not discover declared AppHost projects from '{AppHostCsprojPath}'.", appHostCsprojPath);
            }

            return names;
        }

        public DevBoxAspireSpan[] SnapshotSpans(int limit, bool errorsOnly)
            => otlp.SnapshotSpans(limit, errorsOnly);

        public DevBoxAspireLogLine[] SnapshotLogs(string? resource, int tail)
        {
            var clamped = Math.Clamp(tail, 1, MaxStoredLogs);
            var otlpLogs = otlp.SnapshotLogs(resource, clamped);
            DevBoxAspireLogLine[] localLogs;
            lock (_gate)
            {
                localLogs = [.. _logs.Where(l => string.IsNullOrWhiteSpace(resource) || string.Equals(l.Resource, resource, StringComparison.OrdinalIgnoreCase))];
            }

            return [.. localLogs.Concat(otlpLogs).OrderBy(static l => l.Timestamp).TakeLast(clamped)];
        }

        public async ValueTask DisposeAsync()
        {
            await runCts.CancelAsync().ConfigureAwait(false);
            if (BackgroundTask is { } task)
            {
                try
                {
                    await task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (TimeoutException ex)
                {
                    _lastError = ex.Message;
                }
            }

            runCts.Dispose();
            await otlp.DisposeAsync().ConfigureAwait(false);
            _ = sessionKey;
        }
    }

    private sealed class LocalOtlpReceiver(TimeProvider clock, ILogger logger) : IAsyncDisposable
    {
        private readonly Lock _gate = new();
        private readonly Queue<DevBoxAspireSpan> _spans = new();
        private readonly Queue<DevBoxAspireLogLine> _logs = new();
        private int _droppedProtobuf;
        private WebApplication? _app;

        public string Endpoint { get; private set; } = string.Empty;

        public async Task StartAsync(CancellationToken ct)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            var app = builder.Build();
            app.MapPost("/v1/traces", async (HttpRequest req, CancellationToken reqCt) =>
            {
                if (req.ContentType?.Contains("protobuf", StringComparison.OrdinalIgnoreCase) == true)
                {
                    RecordProtobufRejection("traces", req.ContentType);
                    return Results.StatusCode(415);
                }

                try
                {
                    using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: reqCt).ConfigureAwait(false);
                    IngestTraces(doc.RootElement);
                    return Results.Ok();
                }
                catch (JsonException ex)
                {
                    logger.LogWarning("Rejected malformed OTLP trace payload: {Message}", ex.Message);
                    return Results.BadRequest(new { error = "malformed telemetry" });
                }
            });

            app.MapPost("/v1/logs", async (HttpRequest req, CancellationToken reqCt) =>
            {
                if (req.ContentType?.Contains("protobuf", StringComparison.OrdinalIgnoreCase) == true)
                {
                    RecordProtobufRejection("logs", req.ContentType);
                    return Results.StatusCode(415);
                }

                try
                {
                    using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: reqCt).ConfigureAwait(false);
                    IngestLogs(doc.RootElement);
                    return Results.Ok();
                }
                catch (JsonException ex)
                {
                    logger.LogWarning("Rejected malformed OTLP log payload: {Message}", ex.Message);
                    return Results.BadRequest(new { error = "malformed telemetry" });
                }
            });

            await app.StartAsync(ct).ConfigureAwait(false);
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
            Endpoint = addresses?.Addresses.FirstOrDefault() ?? "http://127.0.0.1:4318";
            _app = app;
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

        private void IngestTraces(JsonElement root)
        {
            if (!root.TryGetProperty("resourceSpans", out var resourceSpans) || resourceSpans.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var rs in resourceSpans.EnumerateArray())
            {
                var serviceName = ExtractServiceName(rs);
                if (!rs.TryGetProperty("scopeSpans", out var scopeSpans) || scopeSpans.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var ss in scopeSpans.EnumerateArray())
                {
                    if (!ss.TryGetProperty("spans", out var spans) || spans.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (var span in spans.EnumerateArray())
                    {
                        var traceId = GetString(span, "traceId") ?? "";
                        var spanId = GetString(span, "spanId") ?? "";
                        var parentSpanId = GetString(span, "parentSpanId");
                        var name = GetString(span, "name") ?? "";
                        var kind = GetString(span, "kind") ?? "Internal";
                        var startNs = ParseNano(span, "startTimeUnixNano");
                        var endNs = ParseNano(span, "endTimeUnixNano");
                        var startUtc = startNs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(startNs / 1_000_000) : clock.GetUtcNow();
                        var durationMs = endNs > startNs ? (endNs - startNs) / 1_000_000.0 : 0.0;
                        var statusCode = "Unset";
                        string? statusMsg = null;

                        if (span.TryGetProperty("status", out var statusElem) && statusElem.ValueKind == JsonValueKind.Object)
                        {
                            statusMsg = GetString(statusElem, "message");
                            if (statusElem.TryGetProperty("code", out var codeProp))
                            {
                                statusCode = codeProp.ValueKind == JsonValueKind.Number
                                    ? (codeProp.GetInt32() == 2 ? "STATUS_CODE_ERROR" : codeProp.GetInt32().ToString(CultureInfo.InvariantCulture))
                                    : (codeProp.GetString() ?? "Unset");
                            }
                        }

                        var httpStatus = ExtractHttpStatusCode(span);
                        var isError = statusCode.Contains("ERROR", StringComparison.OrdinalIgnoreCase)
                            || statusCode == "2"
                            || httpStatus >= 500;

                        lock (_gate)
                        {
                            _spans.Enqueue(new DevBoxAspireSpan(traceId, spanId, parentSpanId, serviceName, name, kind, startUtc, durationMs, statusCode, statusMsg, httpStatus, isError));
                            while (_spans.Count > MaxStoredSpans)
                            {
                                _spans.Dequeue();
                            }
                        }
                    }
                }
            }
        }

        private void RecordProtobufRejection(string signal, string? contentType)
        {
            // A receiver may drop what it cannot read; it may not answer 200 and let the exporter believe it landed.
            // The content type is remote input; keep it on one line so it cannot forge a log record.
            var safeContentType = (contentType ?? string.Empty)
                .Replace("\r", " ", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal);
            var dropped = Interlocked.Increment(ref _droppedProtobuf);
            if (dropped == 1)
            {
                logger.LogWarning(
                    "OTLP {Signal} receiver rejected protobuf payload ({ContentType}); only JSON is ingested, so this session reports no telemetry for it. {Dropped} protobuf request(s) dropped.",
                    signal, safeContentType, dropped);
            }
        }

        private void IngestLogs(JsonElement root)
        {
            if (!root.TryGetProperty("resourceLogs", out var resourceLogs) || resourceLogs.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var rl in resourceLogs.EnumerateArray())
            {
                var serviceName = ExtractServiceName(rl);
                if (!rl.TryGetProperty("scopeLogs", out var scopeLogs) || scopeLogs.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var sl in scopeLogs.EnumerateArray())
                {
                    if (!sl.TryGetProperty("logRecords", out var records) || records.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (var rec in records.EnumerateArray())
                    {
                        var ns = ParseNano(rec, "timeUnixNano");
                        var ts = ns > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ns / 1_000_000) : clock.GetUtcNow();
                        var severity = GetString(rec, "severityText") ?? "INFO";
                        var body = rec.TryGetProperty("body", out var bodyElem)
                            ? (GetString(bodyElem, "stringValue") ?? bodyElem.ToString())
                            : string.Empty;

                        lock (_gate)
                        {
                            _logs.Enqueue(new DevBoxAspireLogLine(ts, serviceName, severity, body));
                            while (_logs.Count > MaxStoredLogs)
                            {
                                _logs.Dequeue();
                            }
                        }
                    }
                }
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

        private static string ExtractServiceName(JsonElement owner)
        {
            if (owner.TryGetProperty("resource", out var res) && res.TryGetProperty("attributes", out var attrs) && attrs.ValueKind == JsonValueKind.Array)
            {
                foreach (var attr in attrs.EnumerateArray())
                {
                    if (string.Equals(GetString(attr, "key"), "service.name", StringComparison.Ordinal) && attr.TryGetProperty("value", out var val))
                    {
                        return GetString(val, "stringValue") ?? "unknown";
                    }
                }
            }

            return "unknown";
        }

        private static int? ExtractHttpStatusCode(JsonElement span)
        {
            if (!span.TryGetProperty("attributes", out var attrs) || attrs.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var attr in attrs.EnumerateArray())
            {
                var key = GetString(attr, "key");
                if (key is "http.response.status_code" or "http.status_code"
                    && attr.TryGetProperty("value", out var val)
                    && val.TryGetProperty("intValue", out var intVal))
                {
                    if (intVal.ValueKind == JsonValueKind.Number && intVal.TryGetInt32(out var code))
                    {
                        return code;
                    }

                    if (intVal.ValueKind == JsonValueKind.String
                        && int.TryParse(intVal.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out code))
                    {
                        return code;
                    }
                }
            }

            return null;
        }

        private static string? GetString(JsonElement elem, string prop)
            => elem.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

        private static long ParseNano(JsonElement elem, string prop)
        {
            if (!elem.TryGetProperty(prop, out var p))
            {
                return 0;
            }

            return p.ValueKind switch
            {
                JsonValueKind.Number when p.TryGetInt64(out var v) => v,
                JsonValueKind.String when long.TryParse(p.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) => v,
                _ => 0,
            };
        }
    }
}
