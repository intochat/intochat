using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Log;
using IntoChat.Aspire.Candidates;
using IntoChat.Aspire.Deployment;
using IntoChat.OS;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Aspire.Verification;

// Verifies a running candidate for both drivers: the durable CandidateNeuron (ICandidateVerifier, its plan's checks only)
// and an engineering run's live-verify (IWorkspaceSandbox.Verify: the AcaJob adapter on AcaJobCandidateHost, the LocalSlot
// adapter on Process or AgentDevSlots), which boots an ephemeral candidate through the
// same workspace and runtime (BuildGate, Publish, Run, WaitHealthy, then Remove), runs the same checks
// (VerificationChecks) and maps their VerificationReport into the run's EngineerLiveReport here, beside the HTTP, UI
// and OTel probes.
internal sealed class CandidateLiveVerifier : ICandidateVerifier, IWorkspaceSandbox
{
    private static readonly TimeSpan DefaultHealthBudget = TimeSpan.FromMinutes(2);

    private readonly CandidateWorkspace? _workspace;
    private readonly ICandidateRuntime? _runtime;
    private readonly IIntoChatOSBrains? _brains;
    private readonly IClusterHost? _cluster;
    private readonly LiveHttpProber _httpProber;
    private readonly TimeSpan _healthBudget;
    private readonly ILogger _logger;

    [ActivatorUtilitiesConstructor]
    public CandidateLiveVerifier(
        CandidateWorkspace? workspace = null,
        ICandidateRuntime? runtime = null,
        IIntoChatOSBrains? brains = null,
        IClusterHost? cluster = null,
        IHttpClientFactory? httpClientFactory = null,
        ILogger<CandidateLiveVerifier>? logger = null)
        : this(workspace, runtime, httpClient: null, DefaultHealthBudget, brains, cluster, httpClientFactory, logger)
    {
    }

    internal CandidateLiveVerifier(
        CandidateWorkspace? workspace,
        ICandidateRuntime? runtime,
        HttpClient? httpClient,
        TimeSpan? healthBudget = null,
        IIntoChatOSBrains? brains = null,
        IClusterHost? cluster = null,
        IHttpClientFactory? httpClientFactory = null,
        ILogger? logger = null)
    {
        _workspace = workspace;
        _runtime = runtime;
        _brains = brains;
        _cluster = cluster;
        _healthBudget = healthBudget is { } b && b > TimeSpan.Zero ? b : DefaultHealthBudget;
        _logger = logger ?? OsConsoleLog.For<CandidateLiveVerifier>();
        _httpProber = new LiveHttpProber(httpClientFactory, httpClient, _logger);
    }

    public bool IsConfigured => _workspace is not null && _runtime is not null;

    public WorkspaceSandboxKind Kind => _runtime is AcaJobCandidateHost ? WorkspaceSandboxKind.AcaJob : WorkspaceSandboxKind.LocalSlot;

    public string? CandidateHost => IsConfigured ? HostKind : null;

    private string HostKind => _runtime?.GetType().Name ?? "Unconfigured";

    async Task<EngineerLiveReport?> IWorkspaceSandbox.Verify(CandidateLiveVerificationRequest request, CancellationToken ct)
        => IsConfigured ? await VerifyCandidateAsync(request, ct).ConfigureAwait(false) : null;

    public Task<VerificationReport> Verify(
        string brainId,
        string sha,
        CandidateEndpoints endpoints,
        VerificationPlan plan,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(plan);
        if (_brains is null)
        {
            throw new InvalidOperationException("CandidateLiveVerifier requires IIntoChatOSBrains to reach the candidate's MCP server.");
        }

        var brain = brainId is ['@', .. var sys] ? DigitalBrain.BrainId.System(sys) : new DigitalBrain.BrainId(brainId);
        var server = _brains.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brain, $"candidate-{sha}").FullKey());
        Func<string, CancellationToken, Task<int>>? spans = _cluster is { } cluster ? (span, token) => cluster.Spans($"candidate-{sha}", span, token) : null;
        return VerificationChecks.Run(server, endpoints.Mcp, brain, $"candidate {sha}", plan, reconcile: true, spans, _logger, ct);
    }

    public async Task<EngineerLiveReport> VerifyCandidateAsync(
        CandidateLiveVerificationRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_workspace is null || _runtime is null)
        {
            const string detail = "Candidate host is not configured; fail-closed live verification refused.";
            return FailReport(
                [new EngineerLiveProbe("candidate-host-required", "host", false, 503, detail)],
                ["span candidate.host status=unconfigured passed=False"],
                detail,
                http5xx: 1,
                errorSpans: 0,
                errorLogs: 1);
        }

        var rawHealthPath = string.IsNullOrWhiteSpace(request.HealthPath) ? "/health" : request.HealthPath;
        if (!TryValidateRelativeHealthPath(rawHealthPath, out var validHealthPath, out var healthPathError))
        {
            return FailReport(
                [new EngineerLiveProbe("candidate-http-health", "host", false, 400, healthPathError!)],
                ["span candidate.http_probe path=invalid passed=False"],
                healthPathError!,
                http4xx: 1,
                errorSpans: 1,
                errorLogs: 1);
        }

        var hasCommittedSha = !string.IsNullOrWhiteSpace(request.CommitSha);
        var sha = NormalizeCandidateSha(request.CommitSha, request.WorktreePath);
        var brainId = string.IsNullOrWhiteSpace(request.BrainId) ? "owner" : request.BrainId.Trim();
        var plan = request.Plan ?? new VerificationPlan([], [], _healthBudget);
        var probes = new List<EngineerLiveProbe>();
        var traces = new List<string>();
        var prepared = false;
        var published = false;
        var count4xx = 0;
        var count5xx = 0;
        var errorSpans = 0;
        var errorLogs = 0;

        try
        {
            // An engineering run boots the SHA its WorkTreeLease already committed; only an uncommitted ad-hoc worktree
            // is prepared here (preparing a committed one again would commit nothing).
            if (!hasCommittedSha)
            {
                var stagedFiles = ReadStagedTouchedFiles(request.WorktreePath, request.ChangedFiles);
                if (stagedFiles.Count > 0)
                {
                    var preparedCandidate = await _workspace.Prepare(sha, request.Goal, stagedFiles, ct).ConfigureAwait(false);
                    sha = preparedCandidate.Sha;
                    prepared = true;
                    traces.Add($"span candidate.prepare host={HostKind} sha={sha} files={stagedFiles.Count} passed=True");
                }
            }

            await _workspace.BuildGate(sha, ct).ConfigureAwait(false);
            traces.Add($"span candidate.gate host={HostKind} sha={sha} passed=True");

            published = true;
            await _runtime.Publish(sha, ct).ConfigureAwait(false);
            traces.Add($"span candidate.publish host={HostKind} sha={sha} passed=True");

            var running = await _runtime.Run(sha, ct).ConfigureAwait(false);
            traces.Add($"span candidate.run host={HostKind} sha={sha} container={running.Container} passed=True");

            await _runtime.WaitHealthy(sha, _healthBudget, ct).ConfigureAwait(false);
            probes.Add(new EngineerLiveProbe(
                "candidate-host-health",
                "host",
                true,
                200,
                $"{HostKind} started isolated candidate '{running.Container}' ({sha}) and passed readiness check."));
            traces.Add($"span candidate.healthy host={HostKind} sha={sha} passed=True");

            var uiBaseUrl = running.Endpoints.Ui.TrimEnd('/');
            var uiProbe = await ProbeHttpAsync("candidate-http-health", "host", uiBaseUrl + validHealthPath, ct).ConfigureAwait(false);
            RecordProbe(uiProbe, probes, traces, $"span candidate.http_probe url={uiBaseUrl}{validHealthPath}", ref count4xx, ref count5xx, ref errorLogs);

            // The plan's checks, the same ones a durable candidate runs.
            var report = await ChecksOf(brainId, sha, running.Endpoints, plan, ct).ConfigureAwait(false);
            foreach (var check in report.Checks)
            {
                var probe = new EngineerLiveProbe($"candidate-mcp-{check.Name}", "mcp", check.Passed, check.Passed ? 200 : 500, check.Detail);
                RecordProbe(probe, probes, traces, $"span candidate.check name={check.Name}", ref count4xx, ref count5xx, ref errorLogs);
            }

            var mcpProbesPassed = report.Passed;

            // The UI surface, checked against the live candidate before teardown.
            var playwrightPassed = uiProbe.Passed;
            if (request.TouchesUi)
            {
                var uiRootUrl = uiBaseUrl + "/";
                var uiRootProbe = await ProbeHttpAsync("candidate-ui-root", "playwright", uiRootUrl, ct).ConfigureAwait(false);
                RecordProbe(uiRootProbe, probes, traces, $"span candidate.ui_root url={uiRootUrl}", ref count4xx, ref count5xx, ref errorLogs);
                if (!uiRootProbe.Passed) { playwrightPassed = false; }

                if (request.VerifyUiAsync is not null)
                {
                    try
                    {
                        var ui = await request.VerifyUiAsync(uiRootUrl, ct).ConfigureAwait(false);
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
            }

            // The candidate's own error spans, when the cluster's telemetry can be read.
            if (_cluster is not null)
            {
                try
                {
                    var errorSpanHits = await _cluster.Spans($"candidate-{sha}", "error", ct).ConfigureAwait(false);
                    var spanOk = errorSpanHits == 0;
                    if (!spanOk) { errorSpans += errorSpanHits; }
                    probes.Add(new EngineerLiveProbe(
                        "candidate-otel-spans",
                        "otel",
                        spanOk,
                        spanOk ? 200 : 500,
                        string.Create(CultureInfo.InvariantCulture, $"Candidate 'candidate-{sha}' reported {errorSpanHits} OTel error span(s).")));
                    traces.Add(string.Create(CultureInfo.InvariantCulture, $"span candidate.otel_audit errors={errorSpanHits} passed={spanOk}"));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "Optional cluster OTel span query skipped for candidate '{Sha}'.", sha);
                }
            }

            var hostHealthy = uiProbe.Passed && count4xx == 0 && count5xx == 0;
            var succeeded = hostHealthy && mcpProbesPassed && playwrightPassed && errorSpans == 0 && errorLogs == 0;
            if (!succeeded && errorSpans == 0) { errorSpans = 1; }

            var summary = string.Create(
                CultureInfo.InvariantCulture,
                $"LiveVerify={succeeded} · Host={HostKind} ({sha}, container={running.Container}), MCP={mcpProbesPassed}, Playwright={playwrightPassed}, 4xx={count4xx}, 5xx={count5xx}, ErrorSpans={errorSpans}, ErrorLogs={errorLogs}.");

            return new EngineerLiveReport(
                Succeeded: succeeded,
                HostHealthy: hostHealthy,
                McpProbesPassed: mcpProbesPassed,
                PlaywrightPassed: playwrightPassed,
                Http4xxCount: count4xx,
                Http5xxCount: count5xx,
                ErrorSpanCount: errorSpans,
                ErrorLogCount: errorLogs,
                Probes: [.. probes],
                TraceSummaries: [.. traces],
                Summary: summary);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, $"Candidate host '{HostKind}' verification failed for '{sha}'.");
            var stage = ex is CandidateHostException che ? che.Stage : "verify";
            var detail = $"{HostKind} failed at stage '{stage}' for '{sha}': {ex.Message}";
            probes.Add(new EngineerLiveProbe("candidate-host-startup", "host", false, 500, detail));
            traces.Add($"span candidate.{stage} host={HostKind} sha={sha} status=ERROR error={ex.GetType().Name}");
            return FailReport(probes, traces, detail, count4xx, Math.Max(1, count5xx), 1, Math.Max(1, errorLogs));
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            if (published)
            {
                try { await _runtime.Remove(sha, cleanup.Token).ConfigureAwait(false); }
                catch (Exception cleanupEx) { _logger.LogSwallowed(cleanupEx, $"Best-effort candidate cleanup failed for '{sha}' on '{HostKind}'."); }
            }

            // Only the worktree prepared here: a committed SHA's worktree belongs to the engineering run.
            if (prepared)
            {
                try { await _workspace.Remove(sha, cleanup.Token).ConfigureAwait(false); }
                catch (Exception cleanupEx) { _logger.LogSwallowed(cleanupEx, $"Best-effort worktree cleanup failed for '{sha}'."); }
            }
        }
    }

    // The engineering run's checks fail closed, as a failed check, when the brains cannot be reached.
    private async Task<VerificationReport> ChecksOf(string brainId, string sha, CandidateEndpoints endpoints, VerificationPlan plan, CancellationToken ct)
    {
        if (_brains is null)
        {
            return new VerificationReport([new VerificationCheck("connect", false, "no brain client to reach the candidate's MCP server")], TimeSpan.Zero);
        }

        return await Verify(brainId, sha, endpoints, plan, ct).ConfigureAwait(false);
    }

    private async Task<EngineerLiveProbe> ProbeHttpAsync(string probeName, string category, string url, CancellationToken ct)
    {
        var outcome = await _httpProber.GetAsync(url, probeName, ct: ct).ConfigureAwait(false);
        return new EngineerLiveProbe(probeName, category, outcome.Passed, outcome.StatusCode, outcome.Detail);
    }

    private static void RecordProbe(
        EngineerLiveProbe probe,
        List<EngineerLiveProbe> probes,
        List<string> traces,
        string tracePrefix,
        ref int count4xx,
        ref int count5xx,
        ref int errorLogs)
    {
        probes.Add(probe);
        LiveHttpProber.TallyStatus(probe.HttpStatus, ref count4xx, ref count5xx);
        if (!probe.Passed) { errorLogs++; }
        traces.Add($"{tracePrefix} status={probe.HttpStatus?.ToString(CultureInfo.InvariantCulture) ?? "err"} passed={probe.Passed}");
    }

    private static EngineerLiveReport FailReport(
        IReadOnlyList<EngineerLiveProbe> probes,
        IReadOnlyList<string> traces,
        string detail,
        int http4xx = 0,
        int http5xx = 0,
        int errorSpans = 1,
        int errorLogs = 1) => new(
            Succeeded: false,
            HostHealthy: false,
            McpProbesPassed: false,
            PlaywrightPassed: false,
            Http4xxCount: http4xx,
            Http5xxCount: http5xx,
            ErrorSpanCount: errorSpans,
            ErrorLogCount: errorLogs,
            Probes: [.. probes],
            TraceSummaries: [.. traces],
            Summary: $"LiveVerify=False · {detail}");

    internal static bool TryValidateRelativeHealthPath(string? rawPath, out string normalizedPath, out string? error)
    {
        normalizedPath = string.Empty;
        error = null;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            normalizedPath = "/health";
            return true;
        }

        if (!rawPath.StartsWith('/')
            || rawPath.StartsWith("//", StringComparison.Ordinal)
            || rawPath.Contains("://", StringComparison.Ordinal)
            || rawPath.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            error = $"Invalid candidate HealthPath '{rawPath}': must be a single-slash relative path without control characters, whitespace, or scheme.";
            return false;
        }

        normalizedPath = rawPath;
        return true;
    }

    private static IReadOnlyDictionary<string, string> ReadStagedTouchedFiles(string? worktreePath, IReadOnlyList<string>? touchedFiles)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(worktreePath) || touchedFiles is not { Count: > 0 } || !Directory.Exists(worktreePath))
        {
            return result;
        }

        foreach (var rel in touchedFiles)
        {
            if (string.IsNullOrWhiteSpace(rel) || Path.IsPathRooted(rel)) { continue; }
            string candidatePath;
            try { candidatePath = PathConfinement.ResolveUnder(worktreePath, rel, refuseLinks: true); }
            catch (ConfinementDenied) { continue; }
            if (!File.Exists(candidatePath)) { continue; }
            result[rel.Replace('\\', '/')] = File.ReadAllText(candidatePath);
        }

        return result;
    }

    internal static string NormalizeCandidateSha(string? commitSha, string worktreePath)
    {
        if (!string.IsNullOrWhiteSpace(commitSha))
        {
            var trimmed = commitSha.Trim().ToLowerInvariant();
            if (trimmed.Length >= 7 && trimmed.All(static c => char.IsAsciiHexDigit(c)))
            {
                return trimmed.Length > 12 ? trimmed[..12] : trimmed;
            }
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(worktreePath ?? "candidate")))[..12];
    }
}
