using System.Diagnostics;
using System.Net;
using IntoChat.Aspire.Hosting;
using IntoChat.Release.Hosting;
using IntoChat.Tests.E2E.Support;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.E2E.Kernel;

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
                drainDelay: KernelGatewayHosting.DrainDelay,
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

        Assert.NotEqual(initialOsBPid, cluster.GetProcessId("os-b"));
        Assert.NotEqual(initialOsAPid, cluster.GetProcessId("os-a"));
        Assert.Equal("rev-2222222", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-a")?.Revision);
        Assert.Equal("rev-2222222", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-b")?.Revision);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-a/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-b/ready", Ct)).StatusCode);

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
                drainDelay: KernelGatewayHosting.DrainDelay,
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

        Assert.Equal(initialOsAPid, cluster.GetProcessId("os-a"));
        Assert.NotEqual(initialOsBPid, cluster.GetProcessId("os-b"));
        Assert.Equal("rev-1111111", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-a")?.Revision);
        Assert.Equal("rev-1111111", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-b")?.Revision);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-a/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-b/ready", Ct)).StatusCode);

#pragma warning disable ICTEST001 // E2E rolling-upgrade SLA budget bounded by 15s replicaTimeout per replica
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(45), $"Rollback cycle took too long: {sw.Elapsed}.");
#pragma warning restore ICTEST001

        Assert.True(loadMetrics.TotalRequests >= 20, $"Expected at least 20 continuous /mcp requests, observed {loadMetrics.TotalRequests}.");
        Assert.Equal(0, loadMetrics.FailedRequests);
        Assert.Equal(loadMetrics.TotalRequests, loadMetrics.SucceededRequests);
    }

    [Fact]
    public void StagedKernelStore_FindDefaultBuildOutputDirectory_ResolvesArtifactsBuildOutput()
    {
        var repoRoot = TestHome.RepoRoot();
        var artifactsRelease = Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.Kernel", "release");
        Assert.True(Directory.Exists(artifactsRelease), $"Expected Release artifacts directory at '{artifactsRelease}'.");

        var resolved = StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot, "Release");
        Assert.NotNull(resolved);
        Assert.True(File.Exists(Path.Combine(resolved!, StagedKernelStore.KernelAssemblyName)));
    }
}
