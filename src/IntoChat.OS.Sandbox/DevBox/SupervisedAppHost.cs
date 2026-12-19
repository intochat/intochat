using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Sandbox.DevBox;

internal sealed class SupervisedAppHost(
    string sessionKey,
    string worktreeRoot,
    string appHostPath,
    OtlpReceiver otlp,
    CancellationTokenSource runCts,
    TimeProvider clock,
    ILogger logger) : IAsyncDisposable
{
    private const int MaxStoredSpans = 500;
    private const int MaxStoredLogs = 1000;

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
                _lastError = string.IsNullOrWhiteSpace(stderr) ? $"AppHost exited with code {exitCode}." : stderr.Trim();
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

            if (DevBoxAppHostDiscovery.TryExtractHttpUrl(line) is { } endpoint)
            {
                UpsertResourceLocked(DevBoxAppHostDiscovery.InferResourceNameFromLine(line) ?? "apphost", "project", "Running", endpoint, _processId);
            }
        }
    }

    public string? FindEndpointForResource(string resourceName)
    {
        lock (_gate)
        {
            return _resources.TryGetValue(resourceName, out var exact) && exact.Endpoints.Length > 0
                ? exact.Endpoints[0]
                : _resources.Values.SelectMany(static r => r.Endpoints).FirstOrDefault();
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
            foreach (var name in DevBoxAppHostDiscovery.DiscoverDeclaredProjectNames(appHostPath).Concat(observedServices))
            {
                if (!_resources.ContainsKey(name))
                {
                    UpsertResourceLocked(name, "project", state, endpoint: null, _processId);
                }
            }

            return [.. _resources.Values.OrderBy(static r => r.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    public DevBoxAspireSpan[] SnapshotSpans(int limit, bool errorsOnly) => otlp.SnapshotSpans(limit, errorsOnly);

    public DevBoxAspireLogLine[] SnapshotLogs(string? resource, int tail)
    {
        var clamped = Math.Clamp(tail, 1, MaxStoredLogs);
        var otlpLogs = otlp.SnapshotLogs(resource, clamped);
        DevBoxAspireLogLine[] consoleLogs;
        lock (_gate)
        {
            consoleLogs = [.. _logs.Where(l => string.IsNullOrWhiteSpace(resource) || string.Equals(l.Resource, resource, StringComparison.OrdinalIgnoreCase))];
        }

        return [.. consoleLogs.Concat(otlpLogs).OrderBy(static l => l.Timestamp).TakeLast(clamped)];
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
            _resources[name] = existing with { State = state, Endpoints = endpoints, PreviewUrl = $"/preview/{Uri.EscapeDataString(sessionKey)}/{Uri.EscapeDataString(name)}/", ProcessId = pid ?? existing.ProcessId };
            return;
        }

        _resources[name] = new DevBoxAspireResource(
            Name: name,
            Kind: kind,
            State: state,
            Endpoints: string.IsNullOrWhiteSpace(endpoint) ? [] : [endpoint],
            PreviewUrl: $"/preview/{Uri.EscapeDataString(sessionKey)}/{Uri.EscapeDataString(name)}/",
            ProcessId: pid);
    }
}
