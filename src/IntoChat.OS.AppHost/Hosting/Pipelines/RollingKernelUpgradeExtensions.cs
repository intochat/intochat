#pragma warning disable ASPIREPIPELINES001
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Pipelines;
using DigitalBrain.Capabilities.Http;
using IntoChat.Aspire.Hosting;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Release;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>Result of a <c>roll-kernel</c> rolling upgrade across multi-replica kernel instances.</summary>
public sealed record RollingKernelUpgradeReport(
    bool Succeeded,
    bool RolledBack,
    string Summary,
    string? TargetRevision,
    string? PreviousRevision,
    bool OsATouched,
    string[] Steps);

/// <summary>
/// Control-plane abstraction for rolling kernel upgrades across <c>os-b</c> and <c>os-a</c>,
/// enabling deterministic unit testing of staging, health/scorecard gating, 15s rollback, and 8s drain delay.
/// </summary>
public interface IRollingReplicaOperator
{
    Task<CandidateVerificationReport> VerifyCandidateAsync(string repoRoot, CancellationToken ct);

    Task<IReadOnlyDictionary<string, string>> StageRevisionAsync(
        string repoRoot,
        string revision,
        IReadOnlyList<string> instances,
        CancellationToken ct);

    Task<bool> RestartInstanceAsync(string instanceName, CancellationToken ct);

    Task<bool> AwaitInstanceReadyAndScorecardAsync(
        string gatewayBaseUrl,
        string instanceName,
        TimeSpan timeout,
        CancellationToken ct);
}

/// <summary>
/// Orchestrates governed <c>roll-kernel</c> upgrades:
/// (1) verify candidate build + MCP simulation + <c>CandidateScore &gt;= BaselineScore</c>;
/// (2) stage immutable binaries under <c>artifacts/staged-kernel/rev-&lt;sha&gt;/</c>;
/// (3) update pointer &amp; restart <c>os-b</c>, await <c>/_instances/os-b/ready == 200</c> + <c>/ai/gi/scorecard</c>;
/// (4) if <c>os-b</c> fails within <c>15s</c>, revert staged pointer AND restart <c>os-b</c> back onto the reverted pointer
///     and await <c>/_instances/os-b/ready == 200</c> (<c>os-a</c> never touched, cluster remains 2-replica healthy);
/// (5) if healthy, wait <see cref="AspireModuleHosting.DrainDelay"/> (<c>8s</c>) and roll <c>os-a</c>.
/// </summary>
public sealed class RollingKernelUpgradeCoordinator(
    IRollingReplicaOperator replicaOperator,
    TimeProvider? timeProvider = null,
    ILogger? logger = null)
{
    public static readonly TimeSpan DefaultReplicaReadyTimeout = TimeSpan.FromSeconds(15);

    private readonly IRollingReplicaOperator _operator = replicaOperator ?? throw new ArgumentNullException(nameof(replicaOperator));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    public async Task<RollingKernelUpgradeReport> ExecuteAsync(
        string repoRoot,
        string gatewayBaseUrl,
        IReadOnlyList<string> instances,
        string? candidateRevision = null,
        TimeSpan? replicaTimeout = null,
        TimeSpan? drainDelay = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(gatewayBaseUrl);
        ArgumentNullException.ThrowIfNull(instances);

        var orderedInstances = instances.Where(static i => !string.IsNullOrWhiteSpace(i)).ToArray();
        if (orderedInstances.Length == 0)
        {
            return new RollingKernelUpgradeReport(false, false, "No kernel replica instances were supplied.", null, null, false, []);
        }

        var steps = new List<string>();
        var timeout = replicaTimeout ?? DefaultReplicaReadyTimeout;
        var drain = drainDelay ?? AspireModuleHosting.DrainDelay;

        // 1. Verify candidate build + MCP simulation + CandidateScore >= BaselineScore.
        var verification = await _operator.VerifyCandidateAsync(repoRoot, cancellationToken).ConfigureAwait(false);
        steps.Add($"verify-candidate:passed={verification.Passed},candidate={verification.CandidateScore},baseline={verification.BaselineScore}");
        if (!verification.Passed || verification.CandidateScore < verification.BaselineScore)
        {
            var reason = string.Create(
                CultureInfo.InvariantCulture,
                $"Candidate verification failed before staging: passed={verification.Passed}, score={verification.CandidateScore} < baseline={verification.BaselineScore}.");
            _logger.LogWarning("{Reason}", reason);
            return new RollingKernelUpgradeReport(false, false, reason, null, null, false, [.. steps]);
        }

        // 2. Stage immutable binaries under artifacts/staged-kernel/rev-<sha>/<instance>/.
        var revision = StagedKernelStore.NormalizeRevisionTag(
            string.IsNullOrWhiteSpace(candidateRevision)
                ? ResolveGitShortSha(repoRoot)
                : candidateRevision);

        var priorPointer = StagedKernelStore.ReadPointer(repoRoot);
        var priorInstancePointers = new Dictionary<string, StagedKernelPointer?>(StringComparer.Ordinal);
        foreach (var inst in orderedInstances)
        {
            priorInstancePointers[inst] = StagedKernelStore.ReadInstancePointer(repoRoot, inst);
        }

        var stagedBinaries = await _operator.StageRevisionAsync(repoRoot, revision, orderedInstances, cancellationToken).ConfigureAwait(false);
        steps.Add($"stage:{revision}:count={stagedBinaries.Count}");

        // Secondary replica rolls first (os-b in ["os-a", "os-b"]).
        var secondary = orderedInstances.Length > 1 ? orderedInstances[^1] : orderedInstances[0];
        var primaries = orderedInstances.Length > 1 ? orderedInstances[..^1] : [];

        // 3. Update pointer & restart os-b, await /_instances/os-b/ready == 200 + /ai/gi/scorecard.
        var secondaryBinary = stagedBinaries[secondary];
        var previousRevision = priorInstancePointers[secondary]?.Revision ?? priorPointer?.Revision;
        StagedKernelStore.UpdateInstancePointer(
            repoRoot,
            secondary,
            revision,
            secondaryBinary,
            previousRevision,
            _timeProvider.GetUtcNow());
        steps.Add($"pointer-updated:{secondary}->{revision}");

        var restartedSecondary = await _operator.RestartInstanceAsync(secondary, cancellationToken).ConfigureAwait(false);
        steps.Add($"restart:{secondary}:{(restartedSecondary ? "ok" : "failed")}");

        var secondaryHealthy = restartedSecondary
            && await _operator.AwaitInstanceReadyAndScorecardAsync(gatewayBaseUrl, secondary, timeout, cancellationToken).ConfigureAwait(false);
        steps.Add($"probe:{secondary}:{(secondaryHealthy ? "ready" : "failed")}");

        // 4. If os-b fails within 15s, revert staged pointer AND restart os-b back onto the reverted pointer and await /_instances/os-b/ready == 200.
        if (!secondaryHealthy)
        {
            var revertedRev = RestoreReplicaPointer(repoRoot, secondary, priorInstancePointers[secondary], priorPointer, _timeProvider.GetUtcNow());
            steps.Add($"rollback-pointer:{secondary}->{revertedRev ?? "<removed>"}");

            var rollbackRestarted = await _operator.RestartInstanceAsync(secondary, cancellationToken).ConfigureAwait(false);
            steps.Add($"rollback-restart:{secondary}:{(rollbackRestarted ? "ok" : "failed")}");

            var rollbackReady = rollbackRestarted
                && await _operator.AwaitInstanceReadyAndScorecardAsync(gatewayBaseUrl, secondary, timeout, cancellationToken).ConfigureAwait(false);
            steps.Add($"rollback-probe:{secondary}:{(rollbackReady ? "ready" : "failed")}");

            var summary = rollbackReady
                ? $"Rolling kernel upgrade aborted: '{secondary}' failed verification within {timeout.TotalSeconds:0}s and was rolled back to '{revertedRev ?? "previous"}'; primary replicas were untouched."
                : $"Rolling kernel upgrade aborted: '{secondary}' failed verification within {timeout.TotalSeconds:0}s, pointer reverted to '{revertedRev ?? "previous"}', but rollback readiness check failed.";

            return new RollingKernelUpgradeReport(
                Succeeded: false,
                RolledBack: true,
                Summary: summary,
                TargetRevision: revision,
                PreviousRevision: revertedRev,
                OsATouched: false,
                Steps: [.. steps]);
        }

        // 5. Healthy: wait DrainDelay (8s) and roll remaining primary replicas (os-a).
        var osATouched = false;
        foreach (var primary in primaries)
        {
            await Task.Delay(drain, _timeProvider, cancellationToken).ConfigureAwait(false);
            steps.Add($"drain-delay:{drain.TotalSeconds:0.###}s");

            var primaryBinary = stagedBinaries[primary];
            var prevPrimaryRev = priorInstancePointers[primary]?.Revision ?? priorPointer?.Revision;
            StagedKernelStore.UpdateInstancePointer(
                repoRoot,
                primary,
                revision,
                primaryBinary,
                prevPrimaryRev,
                _timeProvider.GetUtcNow());
            steps.Add($"pointer-updated:{primary}->{revision}");

            osATouched = true;
            var restartedPrimary = await _operator.RestartInstanceAsync(primary, cancellationToken).ConfigureAwait(false);
            steps.Add($"restart:{primary}:{(restartedPrimary ? "ok" : "failed")}");

            var primaryHealthy = restartedPrimary
                && await _operator.AwaitInstanceReadyAndScorecardAsync(gatewayBaseUrl, primary, timeout, cancellationToken).ConfigureAwait(false);
            steps.Add($"probe:{primary}:{(primaryHealthy ? "ready" : "failed")}");

            if (!primaryHealthy)
            {
                return new RollingKernelUpgradeReport(
                    Succeeded: false,
                    RolledBack: false,
                    Summary: $"Rolling kernel upgrade partially failed while rolling primary replica '{primary}' to '{revision}'.",
                    TargetRevision: revision,
                    PreviousRevision: previousRevision,
                    OsATouched: osATouched,
                    Steps: [.. steps]);
            }
        }

        return new RollingKernelUpgradeReport(
            Succeeded: true,
            RolledBack: false,
            Summary: $"Rolling kernel upgrade to '{revision}' succeeded across [{string.Join(", ", orderedInstances)}].",
            TargetRevision: revision,
            PreviousRevision: previousRevision,
            OsATouched: osATouched,
            Steps: [.. steps]);
    }

    private static string? RestoreReplicaPointer(
        string repoRoot,
        string instanceName,
        StagedKernelPointer? priorInstance,
        StagedKernelPointer? priorGlobal,
        DateTimeOffset now)
    {
        var fallbackRev = priorInstance?.Revision ?? priorGlobal?.Revision;
        string? fallbackBinary = null;
        if (priorInstance?.Instances.TryGetValue(instanceName, out var instBin) == true)
        {
            fallbackBinary = instBin;
        }
        else if (priorGlobal?.Instances.TryGetValue(instanceName, out var globalBin) == true)
        {
            fallbackBinary = globalBin;
        }

        if (!string.IsNullOrWhiteSpace(fallbackRev) && !string.IsNullOrWhiteSpace(fallbackBinary))
        {
            StagedKernelStore.UpdateInstancePointer(
                repoRoot,
                instanceName,
                fallbackRev,
                fallbackBinary,
                priorInstance?.PreviousRevision ?? priorGlobal?.PreviousRevision,
                now);
            return fallbackRev;
        }

        var instPath = StagedKernelStore.InstancePointerPath(repoRoot, instanceName);
        if (File.Exists(instPath))
        {
            File.Delete(instPath);
        }

        if (priorGlobal is not null)
        {
            StagedKernelStore.WritePointer(repoRoot, priorGlobal.Revision, priorGlobal.Instances, priorGlobal.PreviousRevision, now);
            return priorGlobal.Revision;
        }

        var globalPath = StagedKernelStore.PointerPath(repoRoot);
        if (File.Exists(globalPath))
        {
            File.Delete(globalPath);
        }

        return null;
    }

    internal static string ResolveGitShortSha(string repoRoot)
    {
        try
        {
            var psi = new ProcessStartInfo("git", "rev-parse --short=12 HEAD")
            {
                WorkingDirectory = repoRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi);
            if (proc is not null)
            {
                var sha = proc.StandardOutput.ReadToEnd().Trim();
                proc.WaitForExit(3000);
                if (proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(sha))
                {
                    return sha;
                }
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Fall back to timestamp revision token when git is unavailable.
            Trace.TraceWarning("Falling back from git rev-parse during staged revision resolution: {0}", ex.Message);
        }

        return TimeProvider.System.GetUtcNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
    }
}

/// <summary>Live Aspire implementation of <see cref="IRollingReplicaOperator"/>.</summary>
internal sealed class AspireRollingReplicaOperator(
    IConfiguration configuration,
    ISovereignRelease? release,
    IEgress egress,
    ResourceCommandService? commands,
    TimeProvider? timeProvider = null,
    ILogger? logger = null) : IRollingReplicaOperator
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public Task<CandidateVerificationReport> VerifyCandidateAsync(string repoRoot, CancellationToken ct)
    {
        var verifier = new CandidateVerifier(configuration, release, egress, logger);
        return verifier.VerifyAsync(repoRoot, ct);
    }

    public Task<IReadOnlyDictionary<string, string>> StageRevisionAsync(
        string repoRoot,
        string revision,
        IReadOnlyList<string> instances,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var buildDir = StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot)
            ?? throw new DirectoryNotFoundException("Could not find Release build output directory for IntoChat.OS.Kernel.");
        IReadOnlyDictionary<string, string> staged = StagedKernelStore.StageRevision(repoRoot, revision, buildDir, instances);
        return Task.FromResult(staged);
    }

    public async Task<bool> RestartInstanceAsync(string instanceName, CancellationToken ct)
    {
        if (commands is null)
        {
            return false;
        }

        var result = await commands.ExecuteCommandAsync(instanceName, KnownResourceCommands.RestartCommand, ct).ConfigureAwait(false);
        return result.Success;
    }

    public async Task<bool> AwaitInstanceReadyAndScorecardAsync(
        string gatewayBaseUrl,
        string instanceName,
        TimeSpan timeout,
        CancellationToken ct)
    {
        using var http = egress.Client(CandidateVerificationExtensions.CandidateEgressClient);
        http.Timeout = TimeSpan.FromSeconds(5);

        var deadline = _timeProvider.GetUtcNow() + timeout;
        var readyUrl = $"{gatewayBaseUrl.TrimEnd('/')}{AspireModuleHosting.InstancePath(instanceName)}";
        var scorecardUrl = $"{gatewayBaseUrl.TrimEnd('/')}/ai/gi/scorecard";

        while (_timeProvider.GetUtcNow() <= deadline)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var readyResp = await http.GetAsync(readyUrl, ct).ConfigureAwait(false);
                if ((int)readyResp.StatusCode == 200)
                {
                    using var scorecardResp = await http.GetAsync(scorecardUrl, ct).ConfigureAwait(false);
                    if (scorecardResp.IsSuccessStatusCode)
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                logger?.LogDebug(ex, "Waiting for {InstanceName} readiness probe at {ReadyUrl}.", instanceName, readyUrl);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), _timeProvider, ct).ConfigureAwait(false);
        }

        return false;
    }
}

/// <summary>
/// Registers the governed <c>roll-kernel</c> Aspire pipeline step and gateway command.
/// </summary>
public static class RollingKernelUpgradeExtensions
{
    public const string RollKernelStepName = "roll-kernel";

    public static IDistributedApplicationBuilder AddRollingKernelUpgradePipeline(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddOsEgressHost(builder.Configuration);
        _ = builder.Services.AddEgressClient(CandidateVerificationExtensions.CandidateEgressClient, EgressPolicy.LoopbackAllowed);

        builder.Pipeline.AddStep(RollKernelStepName, async context =>
        {
            var repoRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
            var uiPort = builder.Configuration.GetValue(DeploymentProfile.UiPortKey, DeploymentProfile.DefaultUiPort);
            var gatewayUrl = $"http://localhost:{uiPort}";
            var instances = ResourceNames.OsInstances(builder, AspireModuleHosting.ResolveKernelInstances(builder.Configuration));

            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Rolling kernel upgrade across [{string.Join(", ", instances)}]",
                context.CancellationToken);

            var op = context.Services.GetService<IRollingReplicaOperator>()
                ?? new AspireRollingReplicaOperator(
                    builder.Configuration,
                    context.Services.GetService<ISovereignRelease>(),
                    context.Services.GetRequiredService<IEgress>(),
                    context.Services.GetService<ResourceCommandService>(),
                    context.Services.GetService<TimeProvider>(),
                    context.Logger);

            var coordinator = new RollingKernelUpgradeCoordinator(op, context.Services.GetService<TimeProvider>(), context.Logger);
            var report = await coordinator.ExecuteAsync(repoRoot, gatewayUrl, instances, cancellationToken: context.CancellationToken)
                .ConfigureAwait(false);

            if (!report.Succeeded)
            {
                await task.FailAsync(report.Summary, context.CancellationToken);
                throw new InvalidOperationException(report.Summary);
            }

            await task.SucceedAsync(report.Summary, context.CancellationToken);
        });

        return builder;
    }

    public static IResourceBuilder<T> WithRollKernelCommand<T>(
        this IResourceBuilder<T> gateway,
        IDistributedApplicationBuilder builder,
        IReadOnlyList<string> instanceNames)
        where T : IResourceWithEndpoints
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(instanceNames);

        var targets = instanceNames.ToArray();
        var uiPort = builder.Configuration.GetValue(DeploymentProfile.UiPortKey, DeploymentProfile.DefaultUiPort);
        var gatewayUrl = $"http://localhost:{uiPort}";
        var repoRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

        return gateway.WithGovernedCommand(
            RollKernelStepName,
            "Roll Kernel",
            CommandAudience.GuardedConfirmation,
            async context =>
            {
                var op = context.Services.GetService<IRollingReplicaOperator>()
                    ?? new AspireRollingReplicaOperator(
                        builder.Configuration,
                        context.Services.GetService<ISovereignRelease>(),
                        context.Services.GetRequiredService<IEgress>(),
                        context.Services.GetService<ResourceCommandService>(),
                        context.Services.GetService<TimeProvider>(),
                        context.Logger);
                var coordinator = new RollingKernelUpgradeCoordinator(op, context.Services.GetService<TimeProvider>(), context.Logger);
                var report = await coordinator.ExecuteAsync(repoRoot, gatewayUrl, targets, cancellationToken: context.CancellationToken)
                    .ConfigureAwait(false);
                return report.Succeeded
                    ? CommandResults.Success(report.Summary)
                    : CommandResults.Failure(report.Summary);
            },
            new CommandOptions
            {
                IconName = "ArrowSync",
                Visibility = ResourceCommandVisibility.Api,
                Description = "Verify candidate, stage immutable binaries, roll os-b with 15s rollback guard, drain 8s, and roll os-a.",
            });
    }
}
