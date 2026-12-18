using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.CiRunners;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

public sealed record CiRunnerStatusResult(
    CiRunnerPoolSnapshot Snapshot,
    string? DoctorJson = null);

public sealed record CiRunnerLogsResult(
    string PodOrJobId,
    int TailLines,
    string Logs);

public sealed record CiRunnerDispatchResult(
    bool Dispatched,
    string Repository,
    string Workflow,
    string Tier,
    string[] RunnerLabels,
    bool DaemonReachable,
    bool Paused,
    int ConfiguredSlots,
    int ActivePods,
    int QueuedJobs,
    string Message);

/// <summary>
/// MCP tool suite for inspecting and dispatching jobs against the native IntoChat CI Runner pool
/// (<see cref="ICiRunnerPool"/>, tiers <c>little</c> / <c>big</c> / <c>mega</c>).
/// </summary>
[McpServerToolType]
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods)]
internal sealed class CiRunnerTools(
    INeuronProxies brain,
    McpCaller caller,
    ILogger<CiRunnerTools> logger,
    IHttpContextAccessor? httpContextAccessor = null)
{
    internal const string StatusName = "ci_runner_status";
    internal const string LogsName = "ci_runner_logs";
    internal const string DispatchName = "ci_runner_dispatch";

    private const int DefaultTailLines = 200;
    private const int MaxTailLines = 2000;

    private readonly ILogger _logger = logger;

    private BrainId AuthorizeBrain(string tool)
        => LocalBrainToolAuth.AuthorizeBrain(caller, httpContextAccessor, tool);

    private ICiRunnerPool Pool(string tool)
        => brain.Get<ICiRunnerPool>(new NeuronId(AuthorizeBrain(tool), ICiRunnerPool.ModuleId, ICiRunnerPool.DefaultKey));

    [McpServerTool(Name = StatusName), Description("Read IntoChat self-hosted CI runner pool status (little/big/mega slot budgets, active pods, memory, and optional doctor diagnostics).")]
    public Task<CallToolResult> Status(
        [Description("When true, also include orchestrator doctor JSON diagnostics.")] bool includeDoctor = false,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CiRunnerTools>(async () =>
        {
            var pool = Pool(StatusName);
            var snapshot = await pool.Status(cancellationToken).ConfigureAwait(false);
            var doctor = includeDoctor
                ? await pool.DoctorJson(cancellationToken).ConfigureAwait(false)
                : null;
            return McpToolResults.Json(
                new CiRunnerStatusResult(snapshot, doctor),
                KernelMcpJsonContext.Default.CiRunnerStatusResult);
        }, _logger);

    [McpServerTool(Name = LogsName), Description("Read recent stdout/stderr logs for a running or completed IntoChat CI runner pod or job id.")]
    public Task<CallToolResult> Logs(
        [Description("Pod ID or job ID from ci_runner_status.")] string podOrJobId,
        [Description("Maximum number of tail lines to return (1..2000, default 200).")] int tailLines = DefaultTailLines,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CiRunnerTools>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(podOrJobId);
            var clampedLines = Math.Clamp(tailLines, 1, MaxTailLines);
            var logs = await Pool(LogsName).ReadJobLogs(podOrJobId.Trim(), clampedLines, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(
                new CiRunnerLogsResult(podOrJobId.Trim(), clampedLines, logs),
                KernelMcpJsonContext.Default.CiRunnerLogsResult);
        }, _logger);

    [McpServerTool(Name = DispatchName), Description("Prepare the self-hosted CI runner pool (little/big/mega) to accept jobs for a repository and workflow by registering the repository, optionally resuming a paused pool, and verifying configured slot availability. Returns runnerLabels to target in your workflow; does not trigger the remote workflow run itself.")]
    public Task<CallToolResult> Dispatch(
        [Description("Target repository in 'owner/repo' format (for example 'hanzhad/intochat').")] string repository,
        [Description("Workflow filename or job name being prepared for (for example 'ci.yaml' or 'nightly-e2e.yaml').")] string workflow,
        [Description("Target runner tier: 'little', 'big', or 'mega' (default 'big').")] string tier = "big",
        [Description("When true, resume the CI runner pool if it is currently paused.")] bool resumeIfPaused = true,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<CiRunnerTools>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(repository);
            ArgumentException.ThrowIfNullOrWhiteSpace(workflow);

            var normalizedTier = ParseTier(tier);
            var tierLabel = normalizedTier.ToString().ToLowerInvariant();
            var repo = repository.Trim();
            var wf = workflow.Trim();
            var pool = Pool(DispatchName);

            var snapshot = await pool.Status(cancellationToken).ConfigureAwait(false);
            if (!snapshot.MonitoredRepositories.Contains(repo, StringComparer.OrdinalIgnoreCase))
            {
                var updatedRepos = snapshot.MonitoredRepositories.Append(repo).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                snapshot = await pool.ConfigureRepositories(updatedRepos, cancellationToken).ConfigureAwait(false);
            }

            if (snapshot.Paused && resumeIfPaused)
            {
                snapshot = await pool.Resume(cancellationToken).ConfigureAwait(false);
            }

            var budget = snapshot.Tiers.FirstOrDefault(t => t.Tier == normalizedTier);
            var dispatched = snapshot.DaemonReachable && !snapshot.Paused && budget is { ConfiguredSlots: > 0 };
            var message = !snapshot.DaemonReachable
                ? "CI runner orchestrator daemon is not reachable."
                : snapshot.Paused
                    ? "CI runner pool is paused; pass resumeIfPaused=true to resume."
                    : budget is not { ConfiguredSlots: > 0 }
                        ? $"CI runner tier '{tierLabel}' has no configured slots."
                        : $"Runner pool prepared for '{repo}' ({wf}) on tier '{tierLabel}'. Trigger the workflow using the returned runnerLabels to run on this pool.";

            var result = new CiRunnerDispatchResult(
                Dispatched: dispatched,
                Repository: repo,
                Workflow: wf,
                Tier: tierLabel,
                RunnerLabels: ["self-hosted", "Linux", "X64", tierLabel],
                DaemonReachable: snapshot.DaemonReachable,
                Paused: snapshot.Paused,
                ConfiguredSlots: budget?.ConfiguredSlots ?? 0,
                ActivePods: budget?.ActivePods ?? 0,
                QueuedJobs: budget?.QueuedJobs ?? 0,
                Message: message);

            return McpToolResults.Json(result, KernelMcpJsonContext.Default.CiRunnerDispatchResult);
        }, _logger);

    private static CiRunnerSlotTier ParseTier(string? tier)
        => (tier ?? "big").Trim().ToLowerInvariant() switch
        {
            "little" => CiRunnerSlotTier.Little,
            "big" => CiRunnerSlotTier.Big,
            "mega" => CiRunnerSlotTier.Mega,
            _ => throw new ArgumentException($"Unknown CI runner tier '{tier}'. Expected 'little', 'big', or 'mega'.", nameof(tier)),
        };
}
