using System.Collections.Concurrent;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Sandbox.Wire;
using Yarp.ReverseProxy.Forwarder;

namespace IntoChat.OS.Sandbox.DevBox;

internal sealed class DevBoxAspireSupervisor(
    IEgress egress,
    IHttpForwarder forwarder,
    TimeProvider clock,
    ILogger<DevBoxAspireSupervisor> logger) : IAsyncDisposable
{
    private const int MaxStoredSpans = 500;
    private const int MaxStoredLogs = 1000;
    private const int MaxRetainedSnapshots = 64;

    private readonly ConcurrentDictionary<string, SupervisedAppHost> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, RetainedTelemetrySnapshot> _retained = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<string> _retainedOrder = new();

    private sealed record RetainedTelemetrySnapshot(DevBoxAspireResource[] Resources, DevBoxAspireSpan[] Spans, DevBoxAspireLogLine[] Logs);

    private sealed class PreviewUriTransformer(Uri targetUri) : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken ct)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, ct).ConfigureAwait(false);
            proxyRequest.RequestUri = targetUri;
        }
    }

    public async Task<DevBoxAspireStatus> StartAsync(string sessionKey, string worktreeRoot, string? appHostRelativePath, string[]? extraArgs, CancellationToken ct)
    {
        var normalizedRoot = PathConfinement.Normalize(worktreeRoot);
        var appHostPath = DevBoxAppHostDiscovery.ResolveAppHostPath(normalizedRoot, appHostRelativePath);
        if (_sessions.TryRemove(sessionKey, out var previous))
        {
            await previous.DisposeAsync().ConfigureAwait(false);
        }

        var otlp = new OtlpReceiver(clock, logger);
        await otlp.StartAsync(ct).ConfigureAwait(false);
        var runCts = new CancellationTokenSource();
        var session = new SupervisedAppHost(sessionKey, normalizedRoot, appHostPath, otlp, runCts, clock, logger);
        _sessions[sessionKey] = session;
        LaunchAppHostProcess(sessionKey, session, normalizedRoot, appHostPath, otlp.Endpoint, extraArgs, runCts);
        await Task.Delay(TimeSpan.FromMilliseconds(400), clock, ct).ConfigureAwait(false);
        return session.SnapshotStatus();
    }

    public async Task<DevBoxAspireStatus> StopAsync(string sessionKey)
    {
        if (_sessions.TryRemove(sessionKey, out var session))
        {
            RetainSnapshot(sessionKey, session);
            await session.DisposeAsync().ConfigureAwait(false);
            return session.SnapshotStatus();
        }

        return new DevBoxAspireStatus(false, null, null, null, [], 0, null, clock.GetUtcNow());
    }

    public DevBoxAspireResource[] GetResources(string sessionKey)
        => _sessions.TryGetValue(sessionKey, out var session) ? session.SnapshotResources() : LookupRetained(sessionKey)?.Resources ?? [];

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

    public async Task<IResult> ProxyPreviewAsync(HttpContext http, string sessionKey, string resourceName, string? restPath, CancellationToken ct)
    {
        if (!_sessions.TryGetValue(sessionKey, out var session))
        {
            return Results.Json(new SandboxErrorResponse($"No running Aspire session '{sessionKey}'."), SandboxHostJsonContext.Default.SandboxErrorResponse, statusCode: StatusCodes.Status404NotFound);
        }

        var targetBase = session.FindEndpointForResource(resourceName);
        if (string.IsNullOrWhiteSpace(targetBase) || !Uri.TryCreate(targetBase, UriKind.Absolute, out var baseUri))
        {
            return Results.Json(new SandboxErrorResponse($"No HTTP endpoint discovered for resource '{resourceName}'."), SandboxHostJsonContext.Default.SandboxErrorResponse, statusCode: StatusCodes.Status404NotFound);
        }

        var relative = string.IsNullOrWhiteSpace(restPath) ? "/" : "/" + restPath.TrimStart('/');
        var targetUri = new Uri(baseUri, relative + (http.Request.QueryString.HasValue ? http.Request.QueryString.Value : string.Empty));
        using var client = egress.Client("devbox.preview");
        await forwarder.SendAsync(http, baseUri.GetLeftPart(UriPartial.Authority), client, ForwarderRequestConfig.Empty, new PreviewUriTransformer(targetUri), ct).ConfigureAwait(false);
        return Results.Empty;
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

    private void LaunchAppHostProcess(string sessionKey, SupervisedAppHost session, string normalizedRoot, string appHostPath, string otlpEndpoint, string[]? extraArgs, CancellationTokenSource runCts)
    {
        var workDir = Path.GetDirectoryName(appHostPath) ?? normalizedRoot;
        var request = new SandboxProcessRequest(
            "dotnet",
            BuildDotnetRunArgs(appHostPath, extraArgs),
            workDir,
            BuildAspireEnv(otlpEndpoint),
            OnStarted: pid => session.MarkStarted(pid),
            OnOutputLine: line => session.RecordConsoleLine("stdout", line),
            OnErrorLine: line => session.RecordConsoleLine("stderr", line),
            KeepOutput: false);
        session.BackgroundTask = RunAppHostLoopAsync(sessionKey, session, request, runCts.Token);
    }

    private async Task RunAppHostLoopAsync(string sessionKey, SupervisedAppHost session, SandboxProcessRequest request, CancellationToken ct)
    {
        try
        {
            var result = await SandboxProcessRunner.RunAsync(request, ct).ConfigureAwait(false);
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
    }

    private void RetainSnapshot(string sessionKey, SupervisedAppHost session)
    {
        var snapshot = new RetainedTelemetrySnapshot(session.SnapshotResources(), session.SnapshotSpans(MaxStoredSpans, false), session.SnapshotLogs(null, MaxStoredLogs));
        PutRetained(sessionKey, snapshot);
        var baseKey = BaseSessionKey(sessionKey);
        if (!string.Equals(baseKey, sessionKey, StringComparison.OrdinalIgnoreCase))
        {
            PutRetained(baseKey, snapshot);
        }
    }

    private void PutRetained(string key, RetainedTelemetrySnapshot snapshot)
    {
        _retained[key] = snapshot;
        _retainedOrder.Enqueue(key);
        while (_retained.Count > MaxRetainedSnapshots && _retainedOrder.TryDequeue(out var oldest))
        {
            _retained.TryRemove(oldest, out _);
        }
    }

    private RetainedTelemetrySnapshot? LookupRetained(string sessionKey)
        => _retained.TryGetValue(sessionKey, out var exact) ? exact : (_retained.TryGetValue(BaseSessionKey(sessionKey), out var byBase) ? byBase : null);

    private static string BaseSessionKey(string sessionKey)
        => sessionKey.IndexOf(':') is > 0 and var colon ? sessionKey[..colon] : sessionKey;

    private static List<string> BuildDotnetRunArgs(string appHostPath, string[]? extraArgs)
    {
        var args = new List<string> { "run", "--project", appHostPath, "--no-launch-profile" };
        if (extraArgs is { Length: > 0 })
        {
            args.AddRange(extraArgs.Where(static a => !string.IsNullOrWhiteSpace(a)));
        }

        return args;
    }

    private static Dictionary<string, string> BuildAspireEnv(string otlpEndpoint) => new(StringComparer.Ordinal)
    {
        ["INTOCHAT_OTLP_HTTP_ENDPOINT"] = otlpEndpoint,
        ["OTEL_EXPORTER_OTLP_ENDPOINT"] = otlpEndpoint,
        ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/json",
        ["DOTNET_DASHBOARD_OTLP_ENDPOINT_URL"] = otlpEndpoint,
        ["DOTNET_DASHBOARD_OTLP_HTTP_ENDPOINT_URL"] = otlpEndpoint,
        ["ASPIRE_ALLOW_UNSECURED_TRANSPORT"] = "true",
        ["ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS"] = "true",
        ["DOTNET_ENVIRONMENT"] = "Development",
    };
}
