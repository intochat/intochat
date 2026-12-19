using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class DevBoxAspireLocalSupervisor(
    IProcessRunner processes,
    TimeProvider clock,
    ILogger<DevBoxAspireLocalSupervisor> logger) : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, AspireLocalSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, RetainedTelemetrySnapshot> _retained = new(StringComparer.OrdinalIgnoreCase);

    private sealed record RetainedTelemetrySnapshot(
        DevBoxAspireResource[] Resources,
        DevBoxAspireSpan[] Spans,
        DevBoxAspireLogLine[] Logs);

    public async Task<DevBoxAspireStatus> StartAsync(
        string sessionKey, string worktreeRoot, string? appHostRelativePath, string[]? extraArgs, CancellationToken ct)
    {
        var normalizedRoot = PathConfinement.Normalize(worktreeRoot);
        var appHostPath = ResolveAppHostPath(normalizedRoot, appHostRelativePath);
        if (_sessions.TryRemove(sessionKey, out var previous)) { await previous.DisposeAsync().ConfigureAwait(false); }

        var otlp = new DevBoxAspireOtlpReceiver(clock, logger);
        await otlp.StartAsync(ct).ConfigureAwait(false);
        var runCts = new CancellationTokenSource();
        var session = new AspireLocalSession(sessionKey, normalizedRoot, appHostPath, otlp, runCts, clock, logger);
        _sessions[sessionKey] = session;

        var workDir = Path.GetDirectoryName(appHostPath) ?? normalizedRoot;
        var args = BuildRunArgs(appHostPath, extraArgs);
        var env = BuildOtlpEnv(otlp.Endpoint);
        session.BackgroundTask = Task.Run(() => RunHostAsync(session, args, workDir, env, runCts.Token), CancellationToken.None);
        await Task.Delay(TimeSpan.FromMilliseconds(350), clock, ct).ConfigureAwait(false);
        return session.SnapshotStatus();
    }

    private async Task RunHostAsync(
        AspireLocalSession session, string[] args, string workDir, Dictionary<string, string> env, CancellationToken token)
    {
        try
        {
            var result = await processes.RunAsync("dotnet", args, workDir, env, token).ConfigureAwait(false);
            session.RecordExit(result.ExitCode, result.Output, result.Error);
        }
        catch (OperationCanceledException) { session.MarkStopped(); }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Local Aspire host '{SessionKey}' failed.", session.SessionKey);
            session.MarkFailed(ex.Message);
        }
    }

    private static string[] BuildRunArgs(string appHostPath, string[]? extraArgs)
    {
        var args = new List<string> { "run", "--project", appHostPath, "--no-launch-profile" };
        if (extraArgs is { Length: > 0 }) { args.AddRange(extraArgs.Where(static a => !string.IsNullOrWhiteSpace(a))); }
        return [.. args];
    }

    private static Dictionary<string, string> BuildOtlpEnv(string endpoint) => new(StringComparer.Ordinal)
    {
        ["INTOCHAT_OTLP_HTTP_ENDPOINT"] = endpoint,
        ["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint,
        ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/json",
        ["DOTNET_DASHBOARD_OTLP_ENDPOINT_URL"] = endpoint,
        ["DOTNET_DASHBOARD_OTLP_HTTP_ENDPOINT_URL"] = endpoint,
        ["ASPIRE_ALLOW_UNSECURED_TRANSPORT"] = "true",
        ["ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS"] = "true",
        ["DOTNET_ENVIRONMENT"] = "Development",
        ["IntoChatOS__Home"] = ":amnesic:",
        ["ASPNETCORE_URLS"] = "http://127.0.0.1:0",
    };

    public async Task<DevBoxAspireStatus> StopAsync(string sessionKey)
    {
        if (_sessions.TryRemove(sessionKey, out var session))
        {
            var retainedSnapshot = new RetainedTelemetrySnapshot(
                session.SnapshotResources(),
                session.SnapshotSpans(DevBoxAspireOtlpReceiver.MaxStoredSpans, false),
                session.SnapshotLogs(null, DevBoxAspireOtlpReceiver.MaxStoredLogs));
            _retained[sessionKey] = retainedSnapshot;
            var baseKey = BaseSessionKey(sessionKey);
            if (!string.Equals(baseKey, sessionKey, StringComparison.OrdinalIgnoreCase)) { _retained[baseKey] = retainedSnapshot; }
            await session.DisposeAsync().ConfigureAwait(false);
            return session.SnapshotStatus();
        }
        return new DevBoxAspireStatus(false, null, null, null, [], 0, null, clock.GetUtcNow());
    }

    public DevBoxAspireResource[] GetResources(string sessionKey)
        => _sessions.TryGetValue(sessionKey, out var session) ? session.SnapshotResources() : LookupRetained(sessionKey)?.Resources ?? [];

    public DevBoxAspireSpan[] GetTraces(string sessionKey, int limit, bool errorsOnly)
    {
        if (_sessions.TryGetValue(sessionKey, out var session)) { return session.SnapshotSpans(limit, errorsOnly); }
        var clamped = Math.Clamp(limit, 1, DevBoxAspireOtlpReceiver.MaxStoredSpans);
        return [.. (LookupRetained(sessionKey)?.Spans ?? []).Where(s => !errorsOnly || s.IsError).TakeLast(clamped)];
    }

    public DevBoxAspireLogLine[] GetLogs(string sessionKey, string? resource, int tail)
    {
        if (_sessions.TryGetValue(sessionKey, out var session)) { return session.SnapshotLogs(resource, tail); }
        var clamped = Math.Clamp(tail, 1, DevBoxAspireOtlpReceiver.MaxStoredLogs);
        return [.. (LookupRetained(sessionKey)?.Logs ?? [])
            .Where(l => string.IsNullOrWhiteSpace(resource) || string.Equals(l.Resource, resource, StringComparison.OrdinalIgnoreCase))
            .TakeLast(clamped)];
    }

    private RetainedTelemetrySnapshot? LookupRetained(string sessionKey)
        => _retained.TryGetValue(sessionKey, out var exact) ? exact : _retained.GetValueOrDefault(BaseSessionKey(sessionKey));

    private static string BaseSessionKey(string sessionKey)
        => sessionKey.IndexOf(':') is > 0 and var colon ? sessionKey[..colon] : sessionKey;

    public async ValueTask DisposeAsync()
    {
        foreach (var kv in _sessions.ToArray())
        {
            if (_sessions.TryRemove(kv.Key, out var session)) { await session.DisposeAsync().ConfigureAwait(false); }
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
            return File.Exists(resolved) ? resolved : throw new FileNotFoundException($"AppHost project '{clean}' was not found.", clean);
        }
        return Directory.EnumerateFiles(normalizedRoot, "*AppHost*.csproj", SearchOption.AllDirectories)
            .Where(p => !IsIgnoredSubdir(Path.GetRelativePath(normalizedRoot, p).Replace('\\', '/')))
            .OrderBy(static p => p.Length)
            .FirstOrDefault() ?? throw new FileNotFoundException("No *AppHost*.csproj project was found in the workspace.");
    }

    private static bool IsIgnoredSubdir(string rel)
        => rel.StartsWith(".worktrees/", StringComparison.OrdinalIgnoreCase) || rel.Contains("/.worktrees/", StringComparison.OrdinalIgnoreCase)
        || rel.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) || rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
        || rel.StartsWith("obj/", StringComparison.OrdinalIgnoreCase) || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase);
}

internal sealed partial class AspireLocalSession(
    string sessionKey, string worktreeRoot, string appHostPath, DevBoxAspireOtlpReceiver otlp,
    CancellationTokenSource runCts, TimeProvider clock, ILogger logger) : IAsyncDisposable
{
    [GeneratedRegex(@"\bAdd(?:Dotnet)?Project(?:<[^>]+>)?\s*\(\s*""(?<name>[A-Za-z0-9._-]+)""\s*(?:,\s*""(?<rel>[^""]+)"")?", RegexOptions.CultureInvariant)]
    private static partial Regex DeclaredProjectRegex();

    private readonly object _gate = new();
    private readonly List<DevBoxAspireLogLine> _logs = [];
    private bool _running = true;
    private string? _lastError;
    private DateTimeOffset _updatedAt = clock.GetUtcNow();

    public string SessionKey => sessionKey;
    public Task? BackgroundTask { get; set; }

    public void RecordExit(int exitCode, string stdout, string stderr)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            _running = false;
            _updatedAt = now;
            AppendLines(now, "stdout", stdout);
            AppendLines(now, "stderr", stderr);
            if (exitCode != 0) { _lastError = string.IsNullOrWhiteSpace(stderr) ? $"AppHost exited with code {exitCode}." : stderr.Trim(); }
        }
    }

    private void AppendLines(DateTimeOffset now, string stream, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return; }
        foreach (var line in text.Split('\n')) { _logs.Add(new DevBoxAspireLogLine(now, "apphost", stream, line.TrimEnd('\r'))); }
    }

    public void MarkStopped() { lock (_gate) { _running = false; _updatedAt = clock.GetUtcNow(); } }
    public void MarkFailed(string message) { lock (_gate) { _running = false; _lastError = message; _updatedAt = clock.GetUtcNow(); } }

    public DevBoxAspireStatus SnapshotStatus()
    {
        var errorSpans = otlp.SnapshotSpans(DevBoxAspireOtlpReceiver.MaxStoredSpans, errorsOnly: true);
        lock (_gate)
        {
            return new DevBoxAspireStatus(
                _running, Path.GetRelativePath(worktreeRoot, appHostPath).Replace('\\', '/'),
                otlp.Endpoint, null, SnapshotResources(), errorSpans.Length, _lastError, _updatedAt);
        }
    }

    public DevBoxAspireResource[] SnapshotResources()
    {
        var state = _running ? "Running" : (_lastError is null ? "Stopped" : "Failed");
        var list = new List<DevBoxAspireResource> { new("apphost", "project", state, []) };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "apphost" };
        foreach (var declared in DiscoverDeclaredProjectNames())
        {
            if (seen.Add(declared)) { list.Add(new DevBoxAspireResource(declared, "project", state, [])); }
        }
        foreach (var span in otlp.SnapshotSpans(DevBoxAspireOtlpReceiver.MaxStoredSpans, errorsOnly: false))
        {
            if (!string.IsNullOrWhiteSpace(span.ServiceName) && !string.Equals(span.ServiceName, "unknown", StringComparison.OrdinalIgnoreCase) && seen.Add(span.ServiceName))
            {
                list.Add(new DevBoxAspireResource(span.ServiceName, "project", state, []));
            }
        }
        return [.. list];
    }

    private IEnumerable<string> DiscoverDeclaredProjectNames()
    {
        var names = new List<string>();
        try
        {
            var dir = Path.GetDirectoryName(appHostPath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { return names; }
            foreach (var csFile in Directory.EnumerateFiles(dir, "*.cs", SearchOption.TopDirectoryOnly))
            {
                foreach (Match match in DeclaredProjectRegex().Matches(File.ReadAllText(csFile)))
                {
                    var name = match.Groups["name"].Value.Trim();
                    var rel = match.Groups["rel"].Success ? match.Groups["rel"].Value.Trim() : null;
                    if (!string.IsNullOrEmpty(rel) && !File.Exists(Path.GetFullPath(Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar))))) { continue; }
                    if (name.Length > 0) { names.Add(name); }
                }
            }
        }
        catch (IOException ex) { logger.LogWarning(ex, "Could not discover declared AppHost projects from '{AppHostCsprojPath}'.", appHostPath); }
        return names;
    }

    public DevBoxAspireSpan[] SnapshotSpans(int limit, bool errorsOnly) => otlp.SnapshotSpans(limit, errorsOnly);

    public DevBoxAspireLogLine[] SnapshotLogs(string? resource, int tail)
    {
        var clamped = Math.Clamp(tail, 1, DevBoxAspireOtlpReceiver.MaxStoredLogs);
        var otlpLogs = otlp.SnapshotLogs(resource, clamped);
        DevBoxAspireLogLine[] localLogs;
        lock (_gate) { localLogs = [.. _logs.Where(l => string.IsNullOrWhiteSpace(resource) || string.Equals(l.Resource, resource, StringComparison.OrdinalIgnoreCase))]; }
        return [.. localLogs.Concat(otlpLogs).OrderBy(static l => l.Timestamp).TakeLast(clamped)];
    }

    public async ValueTask DisposeAsync()
    {
        await runCts.CancelAsync().ConfigureAwait(false);
        if (BackgroundTask is { } task)
        {
            try { await task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
            catch (OperationCanceledException ex) { logger.LogDebug(ex, "Stopped local Aspire host '{SessionKey}'.", sessionKey); }
            catch (TimeoutException ex) { _lastError = ex.Message; }
        }
        runCts.Dispose();
        await otlp.DisposeAsync().ConfigureAwait(false);
    }
}
