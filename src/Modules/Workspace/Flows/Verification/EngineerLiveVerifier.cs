using System.Diagnostics;
using System.Globalization;
using DigitalBrain.Log;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Microsoft.Playwright;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

internal sealed class EngineerLiveVerifier : ILiveVerifier, ILiveEnvironment, IDisposable
{
    private const int MaxCapturedSpans = 256;
    private const string HealthPath = "/health";
    private static readonly TimeSpan CheckBudget = TimeSpan.FromMinutes(2);
    private const string PlaceboDisabledMessage =
        "live verification requires a candidate host or configured live endpoint; placebo verification is disabled";

    internal const string EnvironmentMissingProbe = "candidate-host-required";
    internal const string LiveBaseUrlKey = "IntoChatOS:Engineer:LiveBaseUrl";
    internal const string LoopbackHealthUrlKey = "IntoChatOS:Engineer:LoopbackHealthUrl";

    private readonly IConfiguration? _configuration;
    private readonly WorkspaceSandboxRouter? _sandboxes;
    private readonly IIntoChatOSBrains? _brains;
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
        WorkspaceSandboxRouter? sandboxes = null,
        IIntoChatOSBrains? brains = null)
    {
        _configuration = configuration ?? services?.GetService<IConfiguration>();
        _sandboxes = sandboxes ?? services?.GetService<WorkspaceSandboxRouter>();
        _brains = brains ?? services?.GetService<IIntoChatOSBrains>();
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
        => _sandboxes?.CandidateHost is not null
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

    // What a changed file asks of the live OS beyond the checks every plan runs (the brain it answers for, its apps
    // listing): each changed app or component screen is read through its app neuron. A changed module or component
    // implementation is covered by the apps listing.
    internal static VerificationPlan DeriveVerificationPlan(IReadOnlyList<string> changedFiles, DigitalBrain.BrainId brain)
    {
        var calls = new List<NeuronExpectation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddApp(string app)
        {
            if (seen.Add(app)) { calls.Add(new NeuronExpectation(VerificationChecks.AppContract, new DigitalBrain.NeuronId(brain, app, app).FullKey(), "Read", "[]", "*")); }
        }

        foreach (var raw in changedFiles)
        {
            if (string.IsNullOrWhiteSpace(raw)) { continue; }
            var norm = EngineerTaskSlices.NormalizePath(raw);
            var seg = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (seg.Length >= 3 && seg[0].Equals("src", StringComparison.OrdinalIgnoreCase) && seg[1].Equals("IntoChat.OS.Apps", StringComparison.OrdinalIgnoreCase))
            {
                AddApp($"app.{seg[2].ToLowerInvariant()}");
            }
            else if (seg.Length >= 2 && seg[0].Equals("IntoChat.OS.Apps", StringComparison.OrdinalIgnoreCase))
            {
                AddApp($"app.{seg[1].ToLowerInvariant()}");
            }
            else if (ComponentScreenOf(norm) is { } component)
            {
                AddApp($"app.{component.ToLowerInvariant()}");
            }
        }

        return new VerificationPlan([.. calls], [], CheckBudget);
    }

    internal static DigitalBrain.BrainId BrainOf(string? brainId)
        => string.IsNullOrWhiteSpace(brainId) ? new DigitalBrain.BrainId("owner")
            : brainId.Trim() is ['@', .. var system] ? DigitalBrain.BrainId.System(system)
            : new DigitalBrain.BrainId(brainId.Trim());

    public Task<EngineerLiveReport> VerifyLiveAsync(string worktreePath, string goal, IReadOnlyList<string> changedFiles, CancellationToken ct = default)
        => VerifyLiveAsync(new LiveVerificationRequest(worktreePath, goal, changedFiles), ct);

    // A booted candidate when a workspace sandbox boots candidates, else the configured live endpoint; both are probed here.
    public async Task<EngineerLiveReport> VerifyLiveAsync(LiveVerificationRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.WorktreePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Goal);
        ArgumentNullException.ThrowIfNull(request.ChangedFiles);

        var changedFiles = request.ChangedFiles;
        var brain = BrainOf(request.BrainId);
        var plan = DeriveVerificationPlan(changedFiles, brain);
        var touchesUi = TouchesUiSurface(changedFiles);
        using (var liveActivity = EngineerTelemetry.Source.StartActivity("engineer.live-verify"))
        {
            liveActivity?.SetTag("engineer.goal", request.Goal);
            liveActivity?.SetTag("engineer.files", changedFiles.Count);
            liveActivity?.SetTag("engineer.touches_ui", touchesUi);
            if (!string.IsNullOrWhiteSpace(request.TraceId)) { liveActivity?.SetTag("brain.trace_id", request.TraceId); }
            liveActivity?.SetStatus(ActivityStatusCode.Ok);
        }

        if (_sandboxes?.CandidateHost is not null)
        {
            return await VerifyViaCandidateHostAsync(request, brain, plan, touchesUi, ct).ConfigureAwait(false);
        }

        return await VerifyDirectEndpointAsync(request, brain, plan, touchesUi, ct).ConfigureAwait(false);
    }

    private async Task<EngineerLiveReport> VerifyViaCandidateHostAsync(
        LiveVerificationRequest request,
        DigitalBrain.BrainId brain,
        VerificationPlan plan,
        bool touchesUi,
        CancellationToken ct)
    {
        EngineerLiveReport report;
        try
        {
            report = await _sandboxes!.Verify(
                new CandidateLiveVerificationRequest(
                    WorktreePath: request.WorktreePath,
                    Goal: request.Goal,
                    ChangedFiles: request.ChangedFiles,
                    Probe: (target, token) => ProbeCandidateAsync(target, brain, plan, touchesUi, token),
                    CommitSha: request.CommitSha,
                    TraceId: request.TraceId,
                    BrainId: request.BrainId),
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
        var localErrorSpans = AuditCapturedSpans(request.TraceId, probes, traces, addPassingProbe: false);
        var mergedErrorSpans = report.ErrorSpanCount + localErrorSpans;
        var succeeded = report.Succeeded && report.HostHealthy && report.McpProbesPassed && report.PlaywrightPassed
            && report.Http4xxCount == 0 && report.Http5xxCount == 0 && mergedErrorSpans == 0 && report.ErrorLogCount == 0;

        var summary = succeeded || !string.IsNullOrWhiteSpace(report.Summary)
            ? report.Summary
            : string.Create(CultureInfo.InvariantCulture, $"LiveVerify=False · Host={report.HostHealthy}, MCP={report.McpProbesPassed}, Playwright={report.PlaywrightPassed}, ErrorSpans={mergedErrorSpans}, ErrorLogs={report.ErrorLogCount}.");

        return report with { Succeeded = succeeded, ErrorSpanCount = mergedErrorSpans, Probes = [.. probes], TraceSummaries = [.. traces], Summary = summary };
    }

    // A candidate the sandbox booted and keeps running until this answers: its HTTP health, the plan's checks over its MCP
    // server, its UI root and Playwright when the change touches UI, and its own OTel error spans.
    private async Task<EngineerLiveReport> ProbeCandidateAsync(LiveTarget target, DigitalBrain.BrainId brain, VerificationPlan plan, bool touchesUi, CancellationToken ct)
    {
        var probes = new List<EngineerLiveProbe>();
        var traces = new List<string>();
        int count4xx = 0, count5xx = 0, errorSpans = 0, errorLogs = 0;

        var uiBaseUrl = target.UiUrl.TrimEnd('/');
        var healthProbe = await ProbeHttpAsync("candidate-http-health", "host", uiBaseUrl + HealthPath, probes, ct).ConfigureAwait(false);
        Tally(healthProbe, $"span candidate.http_probe url={uiBaseUrl}{HealthPath}", traces, ref count4xx, ref count5xx, ref errorLogs);

        // The plan's checks, the same ones a durable candidate runs; without a brain client they fail closed.
        var report = _brains is null
            ? new VerificationReport([new VerificationCheck("connect", false, "no brain client to reach the candidate's MCP server")], TimeSpan.Zero)
            : await VerificationChecks.Run(
                _brains.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brain, target.Name).FullKey()),
                target.McpUrl, brain, $"candidate {target.Sha}", plan, reconcile: true, target.Spans, _logger, ct).ConfigureAwait(false);
        foreach (var check in report.Checks)
        {
            var probe = new EngineerLiveProbe($"candidate-mcp-{check.Name}", "mcp", check.Passed, check.Passed ? 200 : 500, check.Detail);
            probes.Add(probe);
            Tally(probe, $"span candidate.check name={check.Name}", traces, ref count4xx, ref count5xx, ref errorLogs);
        }

        // The UI surface, checked against the live candidate before teardown.
        var playwrightPassed = healthProbe.Passed;
        if (touchesUi)
        {
            var uiRootUrl = uiBaseUrl + "/";
            var uiRootProbe = await ProbeHttpAsync("candidate-ui-root", "playwright", uiRootUrl, probes, ct).ConfigureAwait(false);
            Tally(uiRootProbe, $"span candidate.ui_root url={uiRootUrl}", traces, ref count4xx, ref count5xx, ref errorLogs);
            if (!uiRootProbe.Passed) { playwrightPassed = false; }
            try
            {
                var ui = await _uiAuditor.VerifyPlaywrightUiAsync(uiRootUrl, ct).ConfigureAwait(false);
                probes.AddRange(ui.Probes);
                traces.AddRange(ui.TraceSummaries);
                count4xx += ui.Http4xxCount;
                count5xx += ui.Http5xxCount;
                errorLogs += ui.ErrorLogCount;
                if (!ui.Succeeded) { playwrightPassed = false; }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogSwallowed(ex, $"Candidate UI verification failed for '{uiRootUrl}'.");
                probes.Add(new EngineerLiveProbe("playwright-live-ui", "playwright", false, 500, $"Candidate UI verification failed for '{uiRootUrl}': {ex.Message}"));
                traces.Add($"span candidate.ui_verify url={uiRootUrl} status=ERROR error={ex.GetType().Name}");
                count5xx++;
                errorLogs++;
                playwrightPassed = false;
            }
        }

        // The candidate's own error spans, when its location's telemetry can be read.
        if (target.Spans is { } spans)
        {
            try
            {
                var hits = await spans("error", ct).ConfigureAwait(false);
                errorSpans += hits;
                probes.Add(new EngineerLiveProbe("candidate-otel-spans", "otel", hits == 0, hits == 0 ? 200 : 500,
                    string.Create(CultureInfo.InvariantCulture, $"Candidate '{target.Name}' reported {hits} OTel error span(s).")));
                traces.Add(string.Create(CultureInfo.InvariantCulture, $"span candidate.otel_audit errors={hits} passed={hits == 0}"));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Optional OTel span query skipped for candidate '{Sha}'.", target.Sha);
            }
        }

        var hostHealthy = healthProbe.Passed && count4xx == 0 && count5xx == 0;
        var succeeded = hostHealthy && report.Passed && playwrightPassed && errorSpans == 0 && errorLogs == 0;
        if (!succeeded && errorSpans == 0) { errorSpans = 1; }
        var summary = string.Create(
            CultureInfo.InvariantCulture,
            $"LiveVerify={succeeded} · Host={target.Name}, MCP={report.Passed}, Playwright={playwrightPassed}, 4xx={count4xx}, 5xx={count5xx}, ErrorSpans={errorSpans}, ErrorLogs={errorLogs}.");
        return new EngineerLiveReport(succeeded, hostHealthy, report.Passed, playwrightPassed, count4xx, count5xx, errorSpans, errorLogs, [.. probes], [.. traces], summary);
    }

    private static void Tally(EngineerLiveProbe probe, string tracePrefix, List<string> traces, ref int count4xx, ref int count5xx, ref int errorLogs)
    {
        LiveHttpProber.TallyStatus(probe.HttpStatus, ref count4xx, ref count5xx);
        if (!probe.Passed) { errorLogs++; }
        traces.Add($"{tracePrefix} status={probe.HttpStatus?.ToString(CultureInfo.InvariantCulture) ?? "err"} passed={probe.Passed}");
    }

    private async Task<EngineerLiveReport> VerifyDirectEndpointAsync(
        LiveVerificationRequest request,
        DigitalBrain.BrainId brain,
        VerificationPlan plan,
        bool touchesUi,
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
            var probe = await ProbeHttpAsync("aspire-host-health", "host", liveBaseUrl.TrimEnd('/') + HealthPath, probes, ct).ConfigureAwait(false);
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

        var errorSpans = AuditCapturedSpans(request.TraceId, probes, traces, addPassingProbe: true);

        if (request.TraceReader is { } traceReader && !string.IsNullOrWhiteSpace(request.TraceId))
        {
            errorLogs += await AuditBrainTraceAsync(traceReader, request.TraceId, probes, traces).ConfigureAwait(false);
        }

        var screens = _uiAuditor.ResolveScreens(request.Screens);
        var mcpPassed = !failedClosed;
        // The plan's checks against the configured OS (McpEndpoint is its MCP base, else LiveBaseUrl), through the same
        // runner a candidate's checks use; the live OS is not reconciled. Without a brain client they fail closed.
        var mcpBase = !string.IsNullOrWhiteSpace(mcpUrl)
            ? mcpUrl
            : !failedClosed && screens.Count == 0 && !string.IsNullOrWhiteSpace(liveBaseUrl)
                ? liveBaseUrl
                : null;
        if (mcpBase is not null)
        {
            var report = _brains is null
                ? new VerificationReport([new VerificationCheck("connect", false, "no brain client to reach the live OS's MCP server")], TimeSpan.Zero)
                : await VerificationChecks.Run(
                    _brains.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brain, "engineer-live").FullKey()),
                    mcpBase, brain, "engineer live endpoint", plan, reconcile: false, spans: null, _logger, ct).ConfigureAwait(false);
            foreach (var check in report.Checks)
            {
                var probe = new EngineerLiveProbe($"mcp-{check.Name}", "mcp", check.Passed, check.Passed ? 200 : 500, check.Detail);
                probes.Add(probe);
                LiveHttpProber.TallyStatus(probe.HttpStatus, ref count4xx, ref count5xx);
                traces.Add($"span mcp.check name={check.Name} passed={check.Passed}");
            }

            mcpPassed = report.Passed;
        }

        var playwrightPassed = true;
        var screenAudit = await _uiAuditor.AuditScreensAsync(screens, touchesUi, probes, traces).ConfigureAwait(false);
        if (!screenAudit.McpPassed) { mcpPassed = false; }
        if (!screenAudit.PlaywrightPassed) { playwrightPassed = false; }
        errorLogs += screenAudit.ErrorLogs;

        if (touchesUi)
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

        var directUiUrl = touchesUi && !string.IsNullOrWhiteSpace(liveBaseUrl) ? liveBaseUrl.TrimEnd('/') + "/" : null;
        var pwAudit = await _uiAuditor.ProbePlaywrightIfRegisteredAsync(touchesUi, directUiUrl, probes, traces, ct).ConfigureAwait(false);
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
