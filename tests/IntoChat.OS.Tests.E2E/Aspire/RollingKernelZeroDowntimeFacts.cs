using System.Diagnostics;
using System.Net;
using IntoChat.Aspire.Hosting;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Tests.E2E.Support;
using IntoChat.OS.Tests.Support;

namespace IntoChat.OS.Kernel.Tests.E2E.Aspire;

/// <summary>
/// M7 Adversarial Gate (#1033) for multi-replica YARP gateway + <c>roll-kernel</c>:
/// <list type="number">
/// <item>Continuous concurrent <c>/mcp</c> requests across real YARP + live <c>os-a</c>/<c>os-b</c> replicas during <c>roll-kernel</c> (<c>os-b</c> -&gt; 8s drain -&gt; <c>os-a</c>) prove 0 dropped/failed calls (100% 200 OK).</item>
/// <item>Poisoned <c>os-b</c> startup triggers automatic rollback within 15s back onto the reverted staged pointer (<c>os-b</c> restored to healthy 200, <c>os-a</c> untouched, 0 dropped <c>/mcp</c> calls).</item>
/// <item>Reproduces <c>StagedKernelStore.FindDefaultBuildOutputDirectory</c> failing to resolve <c>artifacts/bin/IntoChat.OS.Kernel/release</c> under <c>UseArtifactsOutput=true</c>.</item>
/// </list>
/// </summary>
public sealed class RollingKernelZeroDowntimeFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RollKernel_RealYarpGatewayAndTwoKernelReplicas_ZeroDroppedMcpRequestsDuringOsBThenOsARoll()
    {
        var sourceBuildDir = SovereignYarpKernelCluster.ResolveKernelBuildDirectory(TestHome.RepoRoot());
        using var stagingHome = new TestHome("ic-roll-stage-");
        var stagingRoot = Path.Combine(stagingHome.Path, "repo");
        var rev1Staged = StagedKernelStore.StageRevision(stagingRoot, "rev-1111111", sourceBuildDir, ["os-a", "os-b"]);
        var now = DateTimeOffset.UtcNow;
        StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-a", "rev-1111111", rev1Staged["os-a"], null, now);
        StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-b", "rev-1111111", rev1Staged["os-b"], null, now);

        await using var cluster = await SovereignYarpKernelCluster.StartAsync(stagingRoot, Ct);
        using var trafficClient = new HttpClient { BaseAddress = cluster.GatewayUri, Timeout = TimeSpan.FromSeconds(10) };

        // Baseline check: both instances ready & scorecard 200 through YARP.
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-a/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-b/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/ai/gi/scorecard", Ct)).StatusCode);

        var initialOsAPid = cluster.GetProcessId("os-a");
        var initialOsBPid = cluster.GetProcessId("os-b");

        var op = new SovereignRollingOperator(cluster, sourceBuildDir, poisonOsBRevision: null);
        var coordinator = new RollingKernelUpgradeCoordinator(op);

        using var loadCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var loadTask = SovereignYarpKernelCluster.RunContinuousMcpLoadAsync(trafficClient, workerCount: 4, loadCts.Token);

        RollingKernelUpgradeReport report;
        try
        {
            report = await coordinator.ExecuteAsync(
                stagingRoot,
                cluster.GatewayUri.ToString().TrimEnd('/'),
                ["os-a", "os-b"],
                candidateRevision: "rev-2222222",
                replicaTimeout: TimeSpan.FromSeconds(15),
                drainDelay: AspireModuleHosting.DrainDelay,
                cancellationToken: Ct);
        }
        finally
        {
            await loadCts.CancelAsync();
        }

        var loadMetrics = await loadTask;

        Assert.True(report.Succeeded, $"Expected roll-kernel to succeed, got: {report.Summary}\nSteps: {string.Join("; ", report.Steps)}");
        Assert.False(report.RolledBack);
        Assert.True(report.OsATouched);
        Assert.Equal(["os-b", "os-a"], op.RestartOrder);

        // Both replicas now run new PIDs from rev-2222222.
        Assert.NotEqual(initialOsBPid, cluster.GetProcessId("os-b"));
        Assert.NotEqual(initialOsAPid, cluster.GetProcessId("os-a"));
        Assert.Equal("rev-2222222", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-a")?.Revision);
        Assert.Equal("rev-2222222", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-b")?.Revision);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-a/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-b/ready", Ct)).StatusCode);

        // Zero dropped or non-200 MCP requests across the entire rolling upgrade.
        Assert.True(loadMetrics.TotalRequests >= 20, $"Expected at least 20 continuous /mcp requests, observed {loadMetrics.TotalRequests}.");
        Assert.Equal(0, loadMetrics.FailedRequests);
        Assert.Equal(loadMetrics.TotalRequests, loadMetrics.SucceededRequests);
    }

    [Fact]
    public async Task RollKernel_PoisonedOsBStartup_AutoRollsBackWithin15SecondsLeavingOsAUntouchedAndZeroDroppedMcpCalls()
    {
        var sourceBuildDir = SovereignYarpKernelCluster.ResolveKernelBuildDirectory(TestHome.RepoRoot());
        using var stagingHome = new TestHome("ic-roll-poison-");
        var stagingRoot = Path.Combine(stagingHome.Path, "repo");
        var rev1Staged = StagedKernelStore.StageRevision(stagingRoot, "rev-1111111", sourceBuildDir, ["os-a", "os-b"]);
        var now = DateTimeOffset.UtcNow;
        StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-a", "rev-1111111", rev1Staged["os-a"], null, now);
        StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-b", "rev-1111111", rev1Staged["os-b"], null, now);

        await using var cluster = await SovereignYarpKernelCluster.StartAsync(stagingRoot, Ct);
        using var trafficClient = new HttpClient { BaseAddress = cluster.GatewayUri, Timeout = TimeSpan.FromSeconds(10) };

        var initialOsAPid = cluster.GetProcessId("os-a");
        var initialOsBPid = cluster.GetProcessId("os-b");

        var op = new SovereignRollingOperator(cluster, sourceBuildDir, poisonOsBRevision: "rev-bad9999");
        var coordinator = new RollingKernelUpgradeCoordinator(op);

        using var loadCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var loadTask = SovereignYarpKernelCluster.RunContinuousMcpLoadAsync(trafficClient, workerCount: 4, loadCts.Token);

        var sw = Stopwatch.StartNew();
        RollingKernelUpgradeReport report;
        try
        {
            report = await coordinator.ExecuteAsync(
                stagingRoot,
                cluster.GatewayUri.ToString().TrimEnd('/'),
                ["os-a", "os-b"],
                candidateRevision: "rev-bad9999",
                replicaTimeout: TimeSpan.FromSeconds(15),
                drainDelay: AspireModuleHosting.DrainDelay,
                cancellationToken: Ct);
        }
        finally
        {
            sw.Stop();
            await loadCts.CancelAsync();
        }

        var loadMetrics = await loadTask;

        Assert.False(report.Succeeded);
        Assert.True(report.RolledBack);
        Assert.False(report.OsATouched);
        Assert.Equal("rev-1111111", report.PreviousRevision);
        Assert.Equal(["os-b", "os-b"], op.RestartOrder);

        // os-a MUST remain untouched (identical PID and pointer), while os-b reverted to rev-1111111 and is healthy 200.
        Assert.Equal(initialOsAPid, cluster.GetProcessId("os-a"));
        Assert.NotEqual(initialOsBPid, cluster.GetProcessId("os-b"));
        Assert.Equal("rev-1111111", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-a")?.Revision);
        Assert.Equal("rev-1111111", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-b")?.Revision);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-a/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-b/ready", Ct)).StatusCode);

        // Poisoned os-b failure + rollback completed within bounded budget (~15s probe + fast restart).
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(45), $"Rollback cycle took too long: {sw.Elapsed}.");

        // Zero dropped or non-200 MCP requests throughout poisoned rollout & rollback.
        Assert.True(loadMetrics.TotalRequests >= 20, $"Expected at least 20 continuous /mcp requests, observed {loadMetrics.TotalRequests}.");
        Assert.Equal(0, loadMetrics.FailedRequests);
        Assert.Equal(loadMetrics.TotalRequests, loadMetrics.SucceededRequests);
    }

    [Fact]
    public void StagedKernelStore_FindDefaultBuildOutputDirectory_ResolvesArtifactsBuildOutput()
    {
        var repoRoot = TestHome.RepoRoot();
        var artifactsRelease = Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.OS.Kernel", "release");
        Assert.True(Directory.Exists(artifactsRelease), $"Expected Release artifacts directory at '{artifactsRelease}'.");

        var resolved = StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot, "Release");
        Assert.NotNull(resolved);
        Assert.True(File.Exists(Path.Combine(resolved!, StagedKernelStore.KernelAssemblyName)));
    }
}
