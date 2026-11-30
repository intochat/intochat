using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Log;
using IntoChat.Aspire.Deployment;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;
using Microsoft.Extensions.Logging;

namespace IntoChat.Aspire.Candidates;

internal sealed record PreparedCandidate(string Sha, string Worktree);
internal sealed record RunningCandidate(string Sha, CandidateEndpoints Endpoints, string Container);

// One location candidates boot on, as an IWorkspaceSandbox: LocalSlotCandidateSandbox (a dev slot, or a process) or
// AcaJobCandidateSandbox. A durable candidate (CandidateNeuron) and an engineering run's live-verify (Verify) boot through
// the same Boot: the candidate's gate, then the location's Publish, Run and WaitHealthy. The git and dotnet steps that
// are the same for every location are CandidateWorkspace's.
internal abstract class CandidateSandbox(CandidateWorkspace? workspace, IClusterHost? cluster, ILogger? logger) : IWorkspaceSandbox
{
    private static readonly TimeSpan DefaultHealthBudget = TimeSpan.FromMinutes(2);

    private readonly ILogger _logger = logger ?? OsConsoleLog.For<CandidateSandbox>();

    public abstract WorkspaceSandboxKind Kind { get; }

    // The candidate runtime's name, or null when this installation has no Workdir to prepare candidates in.
    public string? CandidateHost => workspace is null ? null : GetType().Name;

    internal CandidateWorkspace? Workspace => workspace;

    internal TimeSpan HealthBudget { get; init; } = DefaultHealthBudget;

    internal abstract Task<string> Publish(string sha, CancellationToken ct);           // returns build folder {Workdir}/builds/{sha}
    internal abstract Task<RunningCandidate> Run(string sha, CancellationToken ct);     // image + isolated fresh storage
    internal abstract Task WaitHealthy(string sha, TimeSpan budget, CancellationToken ct); // throws TimeoutException
    internal abstract Task Remove(string sha, CancellationToken ct);                    // what Run started: process, container, sidecars
    internal abstract Task<string[]> Orphans(string[] known, CancellationToken ct);     // removes candidates not in known, returns removed

    // The gate, the build, the start and readiness, in that order. progress hears each step done: Gated, Published,
    // then Started with the endpoints, before readiness is awaited.
    internal async Task<RunningCandidate> Boot(string sha, TimeSpan budget, Func<BootStep, RunningCandidate?, Task>? progress, CancellationToken ct)
    {
        var candidates = workspace ?? throw new CandidateHostException("gate", "No aspire Workdir is configured to prepare candidates in.");
        progress ??= static (_, _) => Task.CompletedTask;
        await candidates.BuildGate(sha, ct).ConfigureAwait(false);
        await progress(BootStep.Gated, null).ConfigureAwait(false);
        await Publish(sha, ct).ConfigureAwait(false);
        await progress(BootStep.Published, null).ConfigureAwait(false);
        var running = await Run(sha, ct).ConfigureAwait(false);
        await progress(BootStep.Started, running).ConfigureAwait(false);
        await WaitHealthy(sha, budget, ct).ConfigureAwait(false);
        return running;
    }

    // The probe target of a booted candidate: its MCP connection and spans are named candidate-{sha}.
    internal LiveTarget TargetOf(RunningCandidate running)
        => new($"candidate-{running.Sha}", running.Sha, running.Endpoints.Ui, running.Endpoints.Mcp,
            cluster is { } host ? (span, token) => host.Spans($"candidate-{running.Sha}", span, token) : null);

    // An engineering run's candidate: boot it (preparing an uncommitted worktree first), let the live verifier probe it,
    // then tear it down whatever the probe answered.
    async Task<EngineerLiveReport?> IWorkspaceSandbox.Verify(CandidateLiveVerificationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (workspace is null) { return null; }

        var host = GetType().Name;
        var hasCommittedSha = !string.IsNullOrWhiteSpace(request.CommitSha);
        var sha = NormalizeCandidateSha(request.CommitSha, request.WorktreePath);
        var traces = new List<string>();
        var prepared = false;
        var published = false;
        try
        {
            // An engineering run boots the SHA its WorkTreeLease already committed; only an uncommitted ad-hoc worktree
            // is prepared here (preparing a committed one again would commit nothing).
            if (!hasCommittedSha && ReadStagedTouchedFiles(request.WorktreePath, request.ChangedFiles) is { Count: > 0 } staged)
            {
                sha = (await workspace.Prepare(sha, request.Goal, staged, ct).ConfigureAwait(false)).Sha;
                prepared = true;
                traces.Add($"span candidate.prepare host={host} sha={sha} files={staged.Count} passed=True");
            }

            var running = await Boot(sha, HealthBudget, (step, _) => { published |= step == BootStep.Gated; return Task.CompletedTask; }, ct).ConfigureAwait(false);
            traces.Add($"span candidate.boot host={host} sha={sha} container={running.Container} passed=True");
            var report = await request.Probe(TargetOf(running), ct).ConfigureAwait(false);
            var probes = new List<EngineerLiveProbe>
            {
                new("candidate-host-health", "host", true, 200, $"{host} started isolated candidate '{running.Container}' ({sha}) and passed readiness check."),
            };
            return report with { Probes = [.. probes, .. report.Probes], TraceSummaries = [.. traces, .. report.TraceSummaries] };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, $"Candidate host '{host}' verification failed for '{sha}'.");
            var stage = ex is CandidateHostException che ? che.Stage : "boot";
            var detail = $"{host} failed at stage '{stage}' for '{sha}': {ex.Message}";
            traces.Add($"span candidate.{stage} host={host} sha={sha} status=ERROR error={ex.GetType().Name}");
            return new EngineerLiveReport(
                Succeeded: false, HostHealthy: false, McpProbesPassed: false, PlaywrightPassed: false,
                Http4xxCount: 0, Http5xxCount: 1, ErrorSpanCount: 1, ErrorLogCount: 1,
                Probes: [new EngineerLiveProbe("candidate-host-startup", "host", false, 500, detail)],
                TraceSummaries: [.. traces],
                Summary: $"LiveVerify=False · {detail}");
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            if (published)
            {
                try { await Remove(sha, cleanup.Token).ConfigureAwait(false); }
                catch (Exception cleanupEx) { _logger.LogSwallowed(cleanupEx, $"Best-effort candidate cleanup failed for '{sha}' on '{host}'."); }
            }

            // Only the worktree prepared here: a committed SHA's worktree belongs to the engineering run.
            if (prepared)
            {
                try { await workspace.Remove(sha, cleanup.Token).ConfigureAwait(false); }
                catch (Exception cleanupEx) { _logger.LogSwallowed(cleanupEx, $"Best-effort worktree cleanup failed for '{sha}'."); }
            }
        }
    }

    private static Dictionary<string, string> ReadStagedTouchedFiles(string? worktreePath, IReadOnlyList<string>? touchedFiles)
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

internal enum BootStep { Gated, Published, Started }

internal sealed class CandidateHostException(string stage, string message) : Exception(message)
{
    public string Stage { get; } = stage;
}
