using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace IntoChat.OS.Sandbox.DevBox;

internal sealed class DevBoxAspireSupervisor(
    IEgress egress,
    TimeProvider clock,
    ILogger<DevBoxAspireSupervisor> logger) : IAsyncDisposable
{
    private const int MaxStoredSpans = 500;
    private const int MaxStoredLogs = 1000;

    private readonly ConcurrentDictionary<string, SupervisedAppHost> _sessions = new(StringComparer.OrdinalIgnoreCase);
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

        var otlp = new OtlpReceiver(clock, logger);
        await otlp.StartAsync(ct).ConfigureAwait(false);

        var runCts = new CancellationTokenSource();
        var session = new SupervisedAppHost(sessionKey, normalizedRoot, appHostPath, otlp, runCts, clock, logger);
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
        };

        var request = new HostProcessRequest("dotnet", args)
        {
            WorkingDirectory = workDir,
            Environment = env,
            KeepOutput = false,
            KillWithParent = true,
            OnStarted = (pid, _) => session.MarkStarted(pid),
            OnOutputLine = line => session.RecordConsoleLine("stdout", line),
            OnErrorLine = line => session.RecordConsoleLine("stderr", line),
        };

        session.BackgroundTask = Task.Run(async () =>
        {
            try
            {
                var result = await HostProcess.RunAsync(request, runCts.Token).ConfigureAwait(false);
                session.MarkExited(result.ExitCode, result.Error);
            }
            catch (OperationCanceledException)
            {
                session.MarkStopped();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Aspire host '{SessionKey}' failed.", sessionKey);
                session.MarkFailed(ex.Message);
            }
        }, CancellationToken.None);

        // Give the AppHost a brief window to emit its initial listening URL or fail fast.
        await Task.Delay(TimeSpan.FromMilliseconds(400), clock, ct).ConfigureAwait(false);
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

    public async Task<IResult> ProxyPreviewAsync(
        HttpContext http,
        string sessionKey,
        string resourceName,
        string? restPath,
        CancellationToken ct)
    {
        if (!_sessions.TryGetValue(sessionKey, out var session))
        {
            return Results.Json(
                new SandboxErrorResponse($"No running Aspire session '{sessionKey}'."),
                SandboxHostJsonContext.Default.SandboxErrorResponse,
                statusCode: StatusCodes.Status404NotFound);
        }

        var targetBase = session.FindEndpointForResource(resourceName);
        if (string.IsNullOrWhiteSpace(targetBase) || !Uri.TryCreate(targetBase, UriKind.Absolute, out var baseUri))
        {
            return Results.Json(
                new SandboxErrorResponse($"No HTTP endpoint discovered for resource '{resourceName}'."),
                SandboxHostJsonContext.Default.SandboxErrorResponse,
                statusCode: StatusCodes.Status404NotFound);
        }

        var relative = string.IsNullOrWhiteSpace(restPath) ? "/" : "/" + restPath.TrimStart('/');
        var query = http.Request.QueryString.HasValue ? http.Request.QueryString.Value : string.Empty;
        var targetUri = new Uri(baseUri, relative + query);

        using var upstreamReq = new HttpRequestMessage(new HttpMethod(http.Request.Method), targetUri);
        if (http.Request.ContentLength > 0 || http.Request.Headers.ContainsKey("Transfer-Encoding"))
        {
            upstreamReq.Content = new StreamContent(http.Request.Body);
            if (!string.IsNullOrWhiteSpace(http.Request.ContentType))
            {
                upstreamReq.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(http.Request.ContentType);
            }
        }

        using var client = egress.Client("devbox.preview");
        using var upstreamResp = await client.SendAsync(upstreamReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        var bytes = await upstreamResp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var contentType = upstreamResp.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
        return Results.Bytes(bytes, contentType, enableRangeProcessing: false);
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
                throw new InvalidOperationException($"AppHost path '{appHostRelativePath}' must be a valid relative path inside the workspace.");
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

    private sealed class SupervisedAppHost(
        string sessionKey,
        string worktreeRoot,
        string appHostPath,
        OtlpReceiver otlp,
        CancellationTokenSource runCts,
        TimeProvider clock,
        ILogger logger) : IAsyncDisposable
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<string, DevBoxAspireResource> _resources = new(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<DevBoxAspireLogLine> _logs = new();
        private bool _running = true;
        private int? _processId;
        private string? _lastError;
        private DateTimeOffset _updatedAt = clock.GetUtcNow();

        public Task? BackgroundTask { get; set; }

        public void MarkStarted(int pid)
        {
            lock (_gate)
            {
                _processId = pid;
                _running = true;
                _updatedAt = clock.GetUtcNow();
                UpsertResourceLocked("apphost", "project", "Running", endpoint: null, pid);
            }
        }

        public void MarkExited(int exitCode, string? stderr)
        {
            lock (_gate)
            {
                _running = false;
                _updatedAt = clock.GetUtcNow();
                if (exitCode != 0)
                {
                    _lastError = string.IsNullOrWhiteSpace(stderr)
                        ? $"AppHost exited with code {exitCode}."
                        : stderr.Trim();
                }

                UpsertResourceLocked("apphost", "project", exitCode == 0 ? "Stopped" : "Failed", endpoint: null, _processId);
            }
        }

        public void MarkStopped()
        {
            lock (_gate)
            {
                _running = false;
                _updatedAt = clock.GetUtcNow();
                UpsertResourceLocked("apphost", "project", "Stopped", endpoint: null, _processId);
            }
        }

        public void MarkFailed(string message)
        {
            lock (_gate)
            {
                _running = false;
                _lastError = message;
                _updatedAt = clock.GetUtcNow();
                UpsertResourceLocked("apphost", "project", "Failed", endpoint: null, _processId);
            }
        }

        public void RecordConsoleLine(string stream, string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            var now = clock.GetUtcNow();
            lock (_gate)
            {
                _updatedAt = now;
                _logs.Enqueue(new DevBoxAspireLogLine(now, "apphost", stream, line));
                while (_logs.Count > MaxStoredLogs)
                {
                    _logs.Dequeue();
                }

                var endpoint = TryExtractHttpUrl(line);
                if (endpoint is not null)
                {
                    var resourceName = InferResourceNameFromLine(line) ?? "apphost";
                    UpsertResourceLocked(resourceName, "project", "Running", endpoint, _processId);
                }
            }
        }

        public string? FindEndpointForResource(string resourceName)
        {
            lock (_gate)
            {
                if (_resources.TryGetValue(resourceName, out var exact) && exact.Endpoints.Length > 0)
                {
                    return exact.Endpoints[0];
                }

                return _resources.Values.SelectMany(static r => r.Endpoints).FirstOrDefault();
            }
        }

        public DevBoxAspireStatus SnapshotStatus()
        {
            var spans = otlp.SnapshotSpans(MaxStoredSpans, errorsOnly: true);
            lock (_gate)
            {
                var relAppHost = Path.GetRelativePath(worktreeRoot, appHostPath).Replace('\\', '/');
                return new DevBoxAspireStatus(
                    Running: _running,
                    AppHostPath: relAppHost,
                    OtlpEndpoint: otlp.Endpoint,
                    PreviewBaseUrl: $"/preview/{Uri.EscapeDataString(sessionKey)}",
                    Resources: [.. _resources.Values.OrderBy(static r => r.Name, StringComparer.OrdinalIgnoreCase)],
                    ErrorSpanCount: spans.Length,
                    LastError: _lastError,
                    UpdatedAt: _updatedAt);
            }
        }

        public DevBoxAspireResource[] SnapshotResources()
        {
            var observedServices = otlp.SnapshotSpans(MaxStoredSpans, errorsOnly: false)
                .Select(static s => s.ServiceName)
                .Where(static s => !string.IsNullOrWhiteSpace(s) && !string.Equals(s, "unknown", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            lock (_gate)
            {
                var state = _running ? "Running" : (_lastError is null ? "Stopped" : "Failed");
                foreach (var declared in DiscoverDeclaredProjectNames(appHostPath))
                {
                    if (!_resources.ContainsKey(declared))
                    {
                        UpsertResourceLocked(declared, "project", state, endpoint: null, _processId);
                    }
                }

                foreach (var svc in observedServices)
                {
                    if (!_resources.ContainsKey(svc))
                    {
                        UpsertResourceLocked(svc, "project", state, endpoint: null, _processId);
                    }
                }

                return [.. _resources.Values.OrderBy(static r => r.Name, StringComparer.OrdinalIgnoreCase)];
            }
        }

        private static IEnumerable<string> DiscoverDeclaredProjectNames(string appHostCsprojPath)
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
                System.Diagnostics.Trace.TraceWarning(ex.Message);
            }

            return names;
        }

        public DevBoxAspireSpan[] SnapshotSpans(int limit, bool errorsOnly)
            => otlp.SnapshotSpans(limit, errorsOnly);

        public DevBoxAspireLogLine[] SnapshotLogs(string? resource, int tail)
        {
            var clamped = Math.Clamp(tail, 1, MaxStoredLogs);
            var otlpLogs = otlp.SnapshotLogs(resource, clamped);
            DevBoxAspireLogLine[] consoleLogs;
            lock (_gate)
            {
                consoleLogs = [.. _logs
                    .Where(l => string.IsNullOrWhiteSpace(resource) || string.Equals(l.Resource, resource, StringComparison.OrdinalIgnoreCase))];
            }

            return [.. consoleLogs
                .Concat(otlpLogs)
                .OrderBy(static l => l.Timestamp)
                .TakeLast(clamped)];
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await runCts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException ex)
            {
                logger.LogDebug(ex, "AppHost cancellation source already disposed for '{SessionKey}'.", sessionKey);
            }

            if (BackgroundTask is { } task)
            {
                try
                {
                    await task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
                {
                    logger.LogDebug(ex, "Waiting for AppHost '{SessionKey}' shutdown completed with {Type}.", sessionKey, ex.GetType().Name);
                }
            }

            runCts.Dispose();
            await otlp.DisposeAsync().ConfigureAwait(false);
        }

        private void UpsertResourceLocked(string name, string kind, string state, string? endpoint, int? pid)
        {
            if (_resources.TryGetValue(name, out var existing))
            {
                var endpoints = string.IsNullOrWhiteSpace(endpoint) || existing.Endpoints.Contains(endpoint, StringComparer.OrdinalIgnoreCase)
                    ? existing.Endpoints
                    : [.. existing.Endpoints, endpoint];
                _resources[name] = existing with
                {
                    State = state,
                    Endpoints = endpoints,
                    PreviewUrl = $"/preview/{Uri.EscapeDataString(sessionKey)}/{Uri.EscapeDataString(name)}/",
                    ProcessId = pid ?? existing.ProcessId,
                };
            }
            else
            {
                _resources[name] = new DevBoxAspireResource(
                    Name: name,
                    Kind: kind,
                    State: state,
                    Endpoints: string.IsNullOrWhiteSpace(endpoint) ? [] : [endpoint],
                    PreviewUrl: $"/preview/{Uri.EscapeDataString(sessionKey)}/{Uri.EscapeDataString(name)}/",
                    ProcessId: pid);
            }
        }

        private static string? TryExtractHttpUrl(string line)
        {
            foreach (var scheme in new[] { "https://", "http://" })
            {
                var idx = line.IndexOf(scheme, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    continue;
                }

                var end = idx;
                while (end < line.Length && !char.IsWhiteSpace(line[end]) && line[end] is not (')' or ']' or '"' or '\'' or ','))
                {
                    end++;
                }

                var candidate = line[idx..end].TrimEnd('.');
                if (Uri.TryCreate(candidate, UriKind.Absolute, out _))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static string? InferResourceNameFromLine(string line)
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith('['))
            {
                var close = trimmed.IndexOf(']');
                if (close > 1 && close < 64)
                {
                    return trimmed[1..close].Trim();
                }
            }

            return null;
        }
    }

    private sealed class OtlpReceiver(TimeProvider clock, ILogger logger) : IAsyncDisposable
    {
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
            app.MapPost("/v1/traces", async (HttpRequest req, CancellationToken reqCt) =>
            {
                if (IsProtobuf(req.ContentType))
                {
                    RecordProtobufRejection("traces", req.ContentType!);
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
                    return Results.Json(
                        new SandboxErrorResponse("malformed telemetry"),
                        SandboxHostJsonContext.Default.SandboxErrorResponse,
                        statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapPost("/v1/logs", async (HttpRequest req, CancellationToken reqCt) =>
            {
                if (IsProtobuf(req.ContentType))
                {
                    RecordProtobufRejection("logs", req.ContentType!);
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
                    return Results.Json(
                        new SandboxErrorResponse("malformed telemetry"),
                        SandboxHostJsonContext.Default.SandboxErrorResponse,
                        statusCode: StatusCodes.Status400BadRequest);
                }
            });

            await app.StartAsync(ct).ConfigureAwait(false);
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
            Endpoint = addresses?.Addresses.FirstOrDefault() ?? "http://127.0.0.1:4318";
            _app = app;
        }

        private static bool IsProtobuf(string? contentType)
            => contentType?.Contains("protobuf", StringComparison.OrdinalIgnoreCase) == true;

        private void RecordProtobufRejection(string signal, string contentType)
        {
            // The content type is remote input; keep it on one line so it cannot forge a log record.
            var safeContentType = contentType
                .Replace("\r", " ", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal);
            var dropped = Interlocked.Increment(ref _droppedProtobuf);
            if (dropped == 1)
            {
                logger.LogWarning(
                    "OTLP {Signal} receiver rejected protobuf payload ({ContentType}); only JSON is ingested, so this session will report no telemetry for it. {DroppedProtobuf} protobuf request(s) dropped this session.",
                    signal,
                    safeContentType,
                    dropped);
            }
            else
            {
                logger.LogDebug(
                    "OTLP {Signal} receiver rejected another protobuf payload ({ContentType}); {DroppedProtobuf} protobuf request(s) dropped this session.",
                    signal,
                    safeContentType,
                    dropped);
            }
        }

        public DevBoxAspireSpan[] SnapshotSpans(int limit, bool errorsOnly)
        {
            var clamped = Math.Clamp(limit, 1, MaxStoredSpans);
            lock (_gate)
            {
                return [.. _spans
                    .Where(s => !errorsOnly || s.IsError)
                    .TakeLast(clamped)];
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
                        var startUtc = startNs > 0
                            ? DateTimeOffset.FromUnixTimeMilliseconds(startNs / 1_000_000)
                            : clock.GetUtcNow();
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

                        var entry = new DevBoxAspireSpan(
                            traceId,
                            spanId,
                            parentSpanId,
                            serviceName,
                            name,
                            kind,
                            startUtc,
                            durationMs,
                            statusCode,
                            statusMsg,
                            httpStatus,
                            isError);

                        lock (_gate)
                        {
                            _spans.Enqueue(entry);
                            while (_spans.Count > MaxStoredSpans)
                            {
                                _spans.Dequeue();
                            }
                        }
                    }
                }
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

        private static string ExtractServiceName(JsonElement resourceOwner)
        {
            if (resourceOwner.TryGetProperty("resource", out var res)
                && res.TryGetProperty("attributes", out var attrs)
                && attrs.ValueKind == JsonValueKind.Array)
            {
                foreach (var attr in attrs.EnumerateArray())
                {
                    if (string.Equals(GetString(attr, "key"), "service.name", StringComparison.Ordinal)
                        && attr.TryGetProperty("value", out var val))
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
