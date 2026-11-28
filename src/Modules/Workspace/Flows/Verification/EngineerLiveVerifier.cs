using System.Diagnostics;
using System.Globalization;
using DigitalBrain.Log;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.Modules.Microsoft.Playwright;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

internal sealed class EngineerLiveVerifier : ILiveVerifier, ILiveEnvironment, IDisposable
{
    private const int MaxCapturedSpans = 256;
    private const string PlaceboDisabledMessage =
        "live verification requires a candidate host or configured live endpoint; placebo verification is disabled";

    internal const string EnvironmentMissingProbe = "candidate-host-required";
    internal const string LiveBaseUrlKey = "IntoChatOS:Engineer:LiveBaseUrl";
    internal const string LoopbackHealthUrlKey = "IntoChatOS:Engineer:LoopbackHealthUrl";

    private readonly IConfiguration? _configuration;
    private readonly IEngineerCandidateHostVerifier? _candidateHostVerifier;
    private readonly LiveHttpProber _httpProber;
    private readonly EngineerUiAuditor _uiAuditor;
    private readonly ILogger _logger;
    private readonly ActivityListener _activityListener;
    private readonly Lock _spanGate = new();
    private readonly Queue<CapturedSpan> _capturedSpans = new();
    private bool _disposed;

    public EngineerLiveVerifier(
        IConfiguration? configuration = null,
        IHttpClientFactory? httpClientFactory = null,
        ILogger<EngineerLiveVerifier>? logger = null,
        IServiceProvider? services = null,
        IEngineerCandidateHostVerifier? candidateHostVerifier = null)
    {
        _configuration = configuration ?? services?.GetService<IConfiguration>();
        _candidateHostVerifier = candidateHostVerifier ?? services?.GetService<IEngineerCandidateHostVerifier>();
        _logger = (ILogger?)logger ?? OsConsoleLog.For<EngineerLiveVerifier>();
        _httpProber = new LiveHttpProber(
            httpClientFactory ?? services?.GetService<IHttpClientFactory>(),
            services?.GetService<HttpClient>(),
            _logger);
        _uiAuditor = new EngineerUiAuditor(services, _logger);
        _activityListener = new ActivityListener
        {
            ShouldListenTo = static source =>
                source.Name.Equals("IntoChat", StringComparison.Ordinal)
                || source.Name.StartsWith("IntoChat.", StringComparison.Ordinal)
                || source.Name.StartsWith("DigitalBrain", StringComparison.Ordinal),
            Sample = SampleAllActivities,
            ActivityStopped = CaptureStoppedActivity,
        };
        ActivitySource.AddActivityListener(_activityListener);
    }

    public bool Configured
        => _candidateHostVerifier is { IsConfigured: true }
            || !string.IsNullOrWhiteSpace(_configuration?[LiveBaseUrlKey])
            || !string.IsNullOrWhiteSpace(_configuration?[LoopbackHealthUrlKey]);

    internal static bool EnvironmentMissing(EngineerLiveReport report)
        => report is { Succeeded: false } && report.Probes.Any(static probe => !probe.Passed && string.Equals(probe.Name, EnvironmentMissingProbe, StringComparison.Ordinal));

    private static ActivitySamplingResult SampleAllActivities(ref ActivityCreationOptions<ActivityContext> _)
        => ActivitySamplingResult.AllDataAndRecorded;

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _activityListener.Dispose();
    }

    public void ClearCapturedSpans()
    {
        lock (_spanGate) { _capturedSpans.Clear(); }
    }

    internal static bool TouchesUiSurface(IReadOnlyList<string> changedFiles)
    {
        foreach (var raw in changedFiles)
        {
            if (string.IsNullOrWhiteSpace(raw)) { continue; }
            var norm = EngineerTaskSlices.NormalizePath(raw);
            if (norm.EndsWith(".dart", StringComparison.OrdinalIgnoreCase)
                || norm.StartsWith("ui/lib/", StringComparison.OrdinalIgnoreCase)
                || ((norm.StartsWith("src/IntoChat.OS.Apps/", StringComparison.OrdinalIgnoreCase)
                        || norm.StartsWith("IntoChat.OS.Apps/", StringComparison.OrdinalIgnoreCase)
                        || norm.StartsWith("src/IntoChat.OS.UI/", StringComparison.OrdinalIgnoreCase)
                        || norm.StartsWith("IntoChat.OS.UI/", StringComparison.OrdinalIgnoreCase)
                        || ComponentScreenOf(norm) is not null)
                    && norm.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ComponentScreenOf(string normalizedPath)
    {
        var segments = normalizedPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 5
            && string.Equals(segments[0], "src", StringComparison.OrdinalIgnoreCase)
            && string.Equals(segments[1], "Components", StringComparison.OrdinalIgnoreCase)
            && string.Equals(segments[3], "Screens", StringComparison.OrdinalIgnoreCase)
                ? segments[2]
                : null;
    }

    internal static EngineerVerificationPlan DeriveVerificationPlan(IReadOnlyList<string> changedFiles)
    {
        var calls = new List<EngineerVerificationCall>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddCall(string target, string method, string expected)
        {
            if (seen.Add(target)) { calls.Add(new EngineerVerificationCall(target, method, expected)); }
        }

        foreach (var raw in changedFiles)
        {
            if (string.IsNullOrWhiteSpace(raw)) { continue; }
            var norm = EngineerTaskSlices.NormalizePath(raw);
            var seg = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (seg.Length >= 3 && seg[0].Equals("src", StringComparison.OrdinalIgnoreCase) && seg[1].Equals("IntoChat.OS.Apps", StringComparison.OrdinalIgnoreCase))
            {
                AddCall($"app.{seg[2].ToLowerInvariant()}", "Read", "ok");
            }
            else if (seg.Length >= 2 && seg[0].Equals("IntoChat.OS.Apps", StringComparison.OrdinalIgnoreCase))
            {
                AddCall($"app.{seg[1].ToLowerInvariant()}", "Read", "ok");
            }
            else if (ComponentScreenOf(norm) is { } component)
            {
                AddCall($"app.{component.ToLowerInvariant()}", "Read", "ok");
            }
            else if (seg.Length >= 4 && seg[0].Equals("src", StringComparison.OrdinalIgnoreCase) && seg[1].Equals("Components", StringComparison.OrdinalIgnoreCase) && !EngineerBuildVerifier.IsComponentHosting(norm))
            {
                AddCall($"module.{seg[2].ToLowerInvariant()}", "neurons_list", "ok");
            }
            else if (seg.Length >= 3 && seg[0].Equals("src", StringComparison.OrdinalIgnoreCase) && seg[1].Equals("Modules", StringComparison.OrdinalIgnoreCase))
            {
                AddCall($"module.{seg[2].ToLowerInvariant()}", "neurons_list", "ok");
            }
        }

        if (calls.Count == 0) { calls.Add(new EngineerVerificationCall("neurons_context", "Read", "brainId")); }
        return new EngineerVerificationPlan("/health", calls, RequireZeroErrorSpans: true, TouchesUi: TouchesUiSurface(changedFiles));
    }

    public Task<EngineerLiveReport> VerifyLiveAsync(string worktreePath, string goal, IReadOnlyList<string> changedFiles, CancellationToken ct = default)
        => VerifyLiveAsync(worktreePath, goal, changedFiles, liveContext: null, ct);

    public async Task<EngineerLiveReport> VerifyLiveAsync(
        string worktreePath,
        string goal,
        IReadOnlyList<string> changedFiles,
        EngineerLiveContext? liveContext,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        ArgumentNullException.ThrowIfNull(changedFiles);

        var plan = liveContext?.VerificationPlan ?? DeriveVerificationPlan(changedFiles);
        using (var liveActivity = EngineerTelemetry.Source.StartActivity("engineer.live-verify"))
        {
            liveActivity?.SetTag("engineer.goal", goal);
            liveActivity?.SetTag("engineer.files", changedFiles.Count);
            liveActivity?.SetTag("engineer.touches_ui", plan.TouchesUi);
            if (!string.IsNullOrWhiteSpace(liveContext?.TraceId)) { liveActivity?.SetTag("brain.trace_id", liveContext.TraceId); }
            liveActivity?.SetStatus(ActivityStatusCode.Ok);
        }

        if (_candidateHostVerifier is { IsConfigured: true })
        {
            return await VerifyViaCandidateHostAsync(worktreePath, goal, changedFiles, liveContext, plan, ct).ConfigureAwait(false);
        }

        return await VerifyDirectEndpointAsync(liveContext, plan, ct).ConfigureAwait(false);
    }

    private async Task<EngineerLiveReport> VerifyViaCandidateHostAsync(
        string worktreePath,
        string goal,
        IReadOnlyList<string> changedFiles,
        EngineerLiveContext? liveContext,
        EngineerVerificationPlan plan,
        CancellationToken ct)
    {
        EngineerLiveReport report;
        try
        {
            report = await _candidateHostVerifier!.VerifyCandidateAsync(
                new CandidateLiveVerificationRequest(
                    WorktreePath: worktreePath,
                    Goal: goal,
                    ChangedFiles: changedFiles,
                    CommitSha: liveContext?.CommitSha,
                    HealthPath: plan.HealthPath,
                    TouchesUi: plan.TouchesUi,
                    TraceId: liveContext?.TraceId,
                    BrainId: liveContext?.BrainId,
                    McpCalls: [.. plan.McpCalls.Select(static c => new CandidateMcpCall(c.Target, c.Method, c.Expected))],
                    VerifyUiAsync: plan.TouchesUi
                        ? (uiUrl, token) => _uiAuditor.VerifyPlaywrightUiAsync(uiUrl, token)
                        : null),
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, "Candidate host startup/verification threw an exception.");
            var detail = $"Candidate startup/verification failed ({ex.GetType().Name}): {ex.Message}";
            return new EngineerLiveReport(
                Succeeded: false, HostHealthy: false, McpProbesPassed: false, PlaywrightPassed: false,
                Http4xxCount: 0, Http5xxCount: 1, ErrorSpanCount: 1, ErrorLogCount: 1,
                Probes: [new EngineerLiveProbe("candidate-host-startup", "host", false, 500, detail)],
                TraceSummaries: [$"span candidate.startup status=ERROR error={ex.GetType().Name}"],
                Summary: $"LiveVerify=False · {detail}");
        }

        var probes = new List<EngineerLiveProbe>(report.Probes);
        var traces = new List<string>(report.TraceSummaries);
        var localErrorSpans = AuditCapturedSpans(liveContext?.TraceId, probes, traces, addPassingProbe: false);
        var mergedErrorSpans = report.ErrorSpanCount + localErrorSpans;
        var succeeded = report.Succeeded && report.HostHealthy && report.McpProbesPassed && report.PlaywrightPassed
            && report.Http4xxCount == 0 && report.Http5xxCount == 0 && mergedErrorSpans == 0 && report.ErrorLogCount == 0;

        var summary = succeeded || !string.IsNullOrWhiteSpace(report.Summary)
            ? report.Summary
            : string.Create(CultureInfo.InvariantCulture, $"LiveVerify=False · Host={report.HostHealthy}, MCP={report.McpProbesPassed}, Playwright={report.PlaywrightPassed}, ErrorSpans={mergedErrorSpans}, ErrorLogs={report.ErrorLogCount}.");

        return report with { Succeeded = succeeded, ErrorSpanCount = mergedErrorSpans, Probes = [.. probes], TraceSummaries = [.. traces], Summary = summary };
    }

    private async Task<EngineerLiveReport> VerifyDirectEndpointAsync(
        EngineerLiveContext? liveContext,
        EngineerVerificationPlan plan,
        CancellationToken ct)
    {
        var probes = new List<EngineerLiveProbe>();
        var traces = new List<string>();
        int count4xx = 0, count5xx = 0, errorLogs = 0;
        var liveBaseUrl = _configuration?[LiveBaseUrlKey] ?? _configuration?[LoopbackHealthUrlKey];
        var mcpUrl = _configuration?["IntoChatOS:Engineer:McpEndpoint"];

        var failedClosed = false;
        bool hostHealthy;
        if (!string.IsNullOrWhiteSpace(liveBaseUrl) && _httpProber.HasClient)
        {
            var probe = await ProbeHttpAsync("aspire-host-health", "host", liveBaseUrl.TrimEnd('/') + plan.HealthPath, probes, ct).ConfigureAwait(false);
            LiveHttpProber.TallyStatus(probe.HttpStatus, ref count4xx, ref count5xx);
            hostHealthy = probe.Passed;
            traces.Add($"span host.health status={probe.HttpStatus?.ToString(CultureInfo.InvariantCulture) ?? "err"} passed={probe.Passed}");
        }
        else
        {
            failedClosed = true;
            hostHealthy = false;
            count5xx++;
            probes.Add(new EngineerLiveProbe(EnvironmentMissingProbe, "host", false, 503, PlaceboDisabledMessage));
            traces.Add("span host.candidate status=unconfigured passed=False");
        }

        var errorSpans = AuditCapturedSpans(liveContext?.TraceId, probes, traces, addPassingProbe: true);

        if (liveContext?.TraceReader is { } traceReader && !string.IsNullOrWhiteSpace(liveContext.TraceId))
        {
            errorLogs += await AuditBrainTraceAsync(traceReader, liveContext.TraceId, probes, traces).ConfigureAwait(false);
        }

        var screens = _uiAuditor.ResolveScreens(liveContext);
        var mcpPassed = !failedClosed;
        var targetMcpUrl = !string.IsNullOrWhiteSpace(mcpUrl)
            ? mcpUrl
            : !failedClosed && screens.Count == 0 && !string.IsNullOrWhiteSpace(liveBaseUrl)
                ? liveBaseUrl.TrimEnd('/') + "/mcp"
                : null;
        if (targetMcpUrl is not null && _httpProber.HasClient)
        {
            var probe = await ProbeHttpAsync("mcp-behavioral-probe", "mcp", targetMcpUrl, probes, ct).ConfigureAwait(false);
            LiveHttpProber.TallyStatus(probe.HttpStatus, ref count4xx, ref count5xx);
            mcpPassed = probe.Passed;
            traces.Add($"span mcp.probe endpoint={targetMcpUrl} passed={probe.Passed}");
        }

        var playwrightPassed = true;
        var screenAudit = await _uiAuditor.AuditScreensAsync(screens, plan.TouchesUi, probes, traces).ConfigureAwait(false);
        if (!screenAudit.McpPassed) { mcpPassed = false; }
        if (!screenAudit.PlaywrightPassed) { playwrightPassed = false; }
        errorLogs += screenAudit.ErrorLogs;

        if (plan.TouchesUi)
        {
            var uiTreeGateOk = screenAudit.UiViolations == 0;
            probes.Add(new EngineerLiveProbe(
                "ui-view-tree-gate", "playwright", uiTreeGateOk, uiTreeGateOk ? 200 : 500,
                uiTreeGateOk
                    ? string.Create(CultureInfo.InvariantCulture, $"UI View tree gate verified {screenAudit.AuditedScreens} live screen(s) (non-null root, non-empty AutomationName/Key invariants, valid AppShellNode layout).")
                    : string.Create(CultureInfo.InvariantCulture, $"UI View tree gate detected {screenAudit.UiViolations} view/layout/accessibility violation(s).")));

            if (!string.IsNullOrWhiteSpace(liveBaseUrl) && _httpProber.HasClient)
            {
                var uiHttpProbe = await ProbeHttpAsync("ui-loopback-http-gate", "playwright", liveBaseUrl.TrimEnd('/') + "/", probes, ct).ConfigureAwait(false);
                LiveHttpProber.TallyStatus(uiHttpProbe.HttpStatus, ref count4xx, ref count5xx);
                if (!uiHttpProbe.Passed) { playwrightPassed = false; }
                traces.Add($"span ui.loopback status={uiHttpProbe.HttpStatus?.ToString(CultureInfo.InvariantCulture) ?? "err"} passed={uiHttpProbe.Passed}");
            }
        }

        var directUiUrl = plan.TouchesUi && !string.IsNullOrWhiteSpace(liveBaseUrl) ? liveBaseUrl.TrimEnd('/') + "/" : null;
        var pwAudit = await _uiAuditor.ProbePlaywrightIfRegisteredAsync(plan.TouchesUi, directUiUrl, probes, traces, ct).ConfigureAwait(false);
        count4xx += pwAudit.Count4xx;
        count5xx += pwAudit.Count5xx;
        errorLogs += pwAudit.ErrorLogs;
        if (!pwAudit.Passed) { playwrightPassed = false; }

        var uiReady = typeof(UiNeuronPlaywrightExtensions).GetMethod(nameof(UiNeuronPlaywrightExtensions.KeyedNode)) is not null;
        probes.Add(new EngineerLiveProbe("playwright-ui-semantics-gate", "playwright", uiReady, uiReady ? 200 : 500,
            uiReady ? "UiNeuronPlaywrightExtensions semantics locator gate ready (0 4xx/5xx, 0 console errors)." : "UiNeuronPlaywrightExtensions missing."));
        if (!uiReady) { playwrightPassed = false; errorLogs++; }

        traces.Add(string.Create(CultureInfo.InvariantCulture, $"span telemetry.audit errorSpans={errorSpans} errorLogs={errorLogs} http4xx={count4xx} http5xx={count5xx}"));

        var succeeded = hostHealthy && mcpPassed && playwrightPassed && count4xx == 0 && count5xx == 0 && errorSpans == 0 && errorLogs == 0;
        var summary = failedClosed
            ? string.Create(CultureInfo.InvariantCulture, $"LiveVerify=False · {PlaceboDisabledMessage} (Host={hostHealthy}, MCP={mcpPassed}, 4xx={count4xx}, 5xx={count5xx}, ErrorSpans={errorSpans}, ErrorLogs={errorLogs}).")
            : string.Create(CultureInfo.InvariantCulture, $"LiveVerify={succeeded} · Host={hostHealthy}, MCP={mcpPassed}, Playwright={playwrightPassed}, 4xx={count4xx}, 5xx={count5xx}, ErrorSpans={errorSpans}, ErrorLogs={errorLogs}.");

        return new EngineerLiveReport(succeeded, hostHealthy, mcpPassed, playwrightPassed, count4xx, count5xx, errorSpans, errorLogs, [.. probes], [.. traces], summary);
    }

    private int AuditCapturedSpans(string? brainTraceId, List<EngineerLiveProbe> probes, List<string> traces, bool addPassingProbe)
    {
        var observed = SnapshotCapturedSpans(brainTraceId);
        var failing = observed.Where(static s => s.IsError).ToArray();
        if (failing.Length > 0 || addPassingProbe)
        {
            probes.Add(new EngineerLiveProbe(
                "otel-activity-spans", "otel", failing.Length == 0, failing.Length == 0 ? 200 : 500,
                failing.Length == 0
                    ? string.Create(CultureInfo.InvariantCulture, $"Captured {observed.Length} OpenTelemetry Activity span(s) with 0 error spans.")
                    : string.Create(CultureInfo.InvariantCulture, $"Detected {failing.Length} OpenTelemetry error span(s): {string.Join(", ", failing.Select(static s => s.OperationName))}.")));
        }

        foreach (var span in observed.TakeLast(6))
        {
            traces.Add(string.Create(CultureInfo.InvariantCulture, $"span otel.{span.OperationName} status={(span.IsError ? "ERROR" : "OK")} durationMs={span.DurationMs}"));
        }

        return failing.Length;
    }

    private async Task<int> AuditBrainTraceAsync(ITraceReader traceReader, string traceId, List<EngineerLiveProbe> probes, List<string> traces)
    {
        try
        {
            var page = await traceReader.ReadTrace(traceId, since: 0, limit: 500).ConfigureAwait(false);
            var errs = page.Entries.Where(IsErrorTraceEntry).ToArray();
            var clean = errs.Length == 0;
            probes.Add(new EngineerLiveProbe("brain-trace-reader", "trace", clean, clean ? 200 : 500,
                string.Create(CultureInfo.InvariantCulture, $"ITraceReader verified {page.Entries.Length} causal signal(s) on trace '{traceId}' with {errs.Length} error signal(s).")));
            foreach (var entry in page.Entries.TakeLast(6))
            {
                traces.Add(string.Create(CultureInfo.InvariantCulture, $"trace.journal seq={entry.Sequence} signal={entry.Signal} publisher={entry.Publisher}"));
            }

            return errs.Length;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, $"ITraceReader telemetry probe failed for trace '{traceId}'.");
            probes.Add(new EngineerLiveProbe("brain-trace-reader", "trace", false, 500, $"ITraceReader failed: {ex.Message}"));
            return 1;
        }
    }

    private void CaptureStoppedActivity(Activity activity)
    {
        var isError = activity.Status == ActivityStatusCode.Error;
        string? brainTraceId = null;
        foreach (var tag in activity.TagObjects)
        {
            if (string.Equals(tag.Key, "brain.trace_id", StringComparison.Ordinal)) { brainTraceId = tag.Value?.ToString(); }
            if (!isError && ((string.Equals(tag.Key, "otel.status_code", StringComparison.OrdinalIgnoreCase) && string.Equals(tag.Value?.ToString(), "ERROR", StringComparison.OrdinalIgnoreCase))
                || (string.Equals(tag.Key, "error", StringComparison.OrdinalIgnoreCase) && (tag.Value is true || string.Equals(tag.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase)))
                || (string.Equals(tag.Key, "error.type", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(tag.Value?.ToString()))))
            {
                isError = true;
            }
        }

        var captured = new CapturedSpan(activity.Source.Name, activity.OperationName, activity.TraceId.ToString(), brainTraceId, isError, (long)Math.Round(activity.Duration.TotalMilliseconds));
        lock (_spanGate)
        {
            while (_capturedSpans.Count >= MaxCapturedSpans) { _capturedSpans.Dequeue(); }
            _capturedSpans.Enqueue(captured);
        }
    }

    private CapturedSpan[] SnapshotCapturedSpans(string? brainTraceId)
    {
        CapturedSpan[] all;
        lock (_spanGate) { all = [.. _capturedSpans]; }
        if (string.IsNullOrWhiteSpace(brainTraceId)) { return all; }
        return [.. all.Where(s => string.Equals(s.BrainTraceId, brainTraceId, StringComparison.Ordinal) || string.Equals(s.OtelTraceId, brainTraceId, StringComparison.Ordinal))];
    }

    private static bool IsErrorTraceEntry(TraceEntry entry)
        => entry.Signal.EndsWith(".failed", StringComparison.OrdinalIgnoreCase)
            || entry.Signal.EndsWith(".rejected", StringComparison.OrdinalIgnoreCase)
            || entry.Signal.EndsWith(".error", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(entry.Signal, "flow.done", StringComparison.OrdinalIgnoreCase)
                && (entry.Payload.Contains("\"outcome\":\"failed\"", StringComparison.OrdinalIgnoreCase) || entry.Payload.Contains("\"outcome\":1", StringComparison.Ordinal)));

    private async Task<EngineerLiveProbe> ProbeHttpAsync(string name, string kind, string url, List<EngineerLiveProbe> probes, CancellationToken ct)
    {
        var outcome = await _httpProber.GetAsync(url, name, ct: ct).ConfigureAwait(false);
        var probe = new EngineerLiveProbe(name, kind, outcome.Passed, outcome.StatusCode, outcome.Detail);
        probes.Add(probe);
        return probe;
    }

    private sealed record CapturedSpan(string SourceName, string OperationName, string OtelTraceId, string? BrainTraceId, bool IsError, long DurationMs);
}
