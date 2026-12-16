using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.Aspire;
using IntoChat.Aspire.Domain;
using IntoChat.Aspire.Hosting;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Release;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Aspire.Hosting.Tests.Unit;

public sealed class RollingKernelUpgradeFacts
{
    [Fact]
    public void ResolveKernelInstances_SupportsDefaultSingleSovereignClusterAndExplicitReplicas()
    {
        var emptyConfig = new ConfigurationBuilder().Build();
        Assert.Equal(["a"], AspireModuleHosting.ResolveKernelInstances(emptyConfig));

        var sovereignConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:Topology"] = "sovereign" })
            .Build();
        Assert.Equal(["a", "b"], AspireModuleHosting.ResolveKernelInstances(sovereignConfig));

        var numericReplicasConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:Kernel:Replicas"] = "2" })
            .Build();
        Assert.Equal(["a", "b"], AspireModuleHosting.ResolveKernelInstances(numericReplicasConfig));

        var listReplicasConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:Kernel:Replicas"] = "a, b" })
            .Build();
        Assert.Equal(["a", "b"], AspireModuleHosting.ResolveKernelInstances(listReplicasConfig));
    }

    [Fact]
    public async Task SovereignCluster_RegistersOsAAndOsBBehindGatewayAndExplicitOrchestrator()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args =
            [
                "--IntoChatOS:Topology=sovereign",
                "--IntoChatOS:Shell:Enabled=false",
                "--IntoChatOS:Ollama:AutoContainer=false",
                "--IntoChatOS:Kernel:Replicas=2",
                "--IntoChatOS:DevContainers:PoolRamLimit=8g",
                "--IntoChatOS:DevContainers:PoolCpuLimit=4",
            ],
            DisableDashboard = true,
        });

        var os = builder.AddIntoChatOS("Modules");
        var orchestrator = builder.AddDevContainerOrchestrator();
        var cluster = builder.AddIntoChatKernelCluster(
            os,
            DeploymentSnapshot.ProjectPath("IntoChat.OS.Kernel"),
            AspireModuleHosting.ResolveKernelInstances(builder.Configuration));
        var gateway = builder.AddIntoChatGateway(os, [.. cluster]);

        Assert.Contains(builder.Resources, static r => r.Name == "os-a");
        Assert.Contains(builder.Resources, static r => r.Name == "os-b");
        Assert.NotNull(gateway);
        Assert.Equal("os-gateway", gateway.Resource.Name);
        Assert.Equal("/_instances/os-a/ready", AspireModuleHosting.InstancePath("os-a"));
        Assert.Equal("/_instances/os-b/ready", AspireModuleHosting.InstancePath("os-b"));
        Assert.Contains(
            gateway.Resource.Annotations.OfType<ResourceCommandAnnotation>(),
            static c => string.Equals(c.Name, CommandPolicy.RollKernelCommand, StringComparison.Ordinal));

        Assert.True(orchestrator.Resource.Annotations.OfType<ExplicitStartupAnnotation>().Any());
        var orchEnv = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var orchCtx = new EnvironmentCallbackContext(builder.ExecutionContext, orchestrator.Resource, orchEnv, TestContext.Current.CancellationToken);
        foreach (var cb in orchestrator.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await cb.Callback(orchCtx);
        }

        Assert.Equal("8g", orchEnv[DevContainerOrchestratorHosting.PoolRamLimitEnvironmentVariable]?.ToString());
        Assert.Equal("4", orchEnv[DevContainerOrchestratorHosting.PoolCpuLimitEnvironmentVariable]?.ToString());
        Assert.Equal("10", orchEnv[DevContainerOrchestratorHosting.CacheMaxGbEnvironmentVariable]?.ToString());

        var osA = Assert.Single(cluster, static k => k.Resource.Name == "os-a").Resource;
        var osAEnv = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var osACtx = new EnvironmentCallbackContext(builder.ExecutionContext, osA, osAEnv, TestContext.Current.CancellationToken);
        foreach (var cb in osA.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await cb.Callback(osACtx);
        }

        Assert.Equal(AspireModuleHosting.DrainDelay.ToString("c"), osAEnv[AspireModuleHosting.DrainDelayVariable]?.ToString());
    }

    [Fact]
    public void StagedKernelStore_IsolatesPerReplicaPointersSoRunningOsABinaryIsNeverBlocked()
    {
        var tempRepo = Path.Combine(Path.GetTempPath(), $"intochat-staged-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempRepo);
            var rev1BinDir = StagedKernelStore.InstanceRevisionDirectory(tempRepo, "rev-1111111", "os-a");
            var rev1BinDirB = StagedKernelStore.InstanceRevisionDirectory(tempRepo, "rev-1111111", "os-b");
            Directory.CreateDirectory(rev1BinDir);
            Directory.CreateDirectory(rev1BinDirB);
            var exeA1 = Path.Combine(rev1BinDir, "IntoChat.OS.Kernel.dll");
            var exeB1 = Path.Combine(rev1BinDirB, "IntoChat.OS.Kernel.dll");
            File.WriteAllText(exeA1, "v1-a");
            File.WriteAllText(exeB1, "v1-b");

            var rev2BinDirB = StagedKernelStore.InstanceRevisionDirectory(tempRepo, "rev-2222222", "os-b");
            Directory.CreateDirectory(rev2BinDirB);
            var exeB2 = Path.Combine(rev2BinDirB, "IntoChat.OS.Kernel.dll");
            File.WriteAllText(exeB2, "v2-b");

            var now = new DateTimeOffset(2026, 12, 16, 1, 0, 0, TimeSpan.Zero);
            StagedKernelStore.UpdateInstancePointer(tempRepo, "os-a", "rev-1111111", exeA1, null, now);
            StagedKernelStore.UpdateInstancePointer(tempRepo, "os-b", "rev-1111111", exeB1, null, now);

            // Simulate Windows holding a lock on os-a's active rev-1111111 binary while rolling os-b onto rev-2222222.
            using var osALock = new FileStream(exeA1, FileMode.Open, FileAccess.Read, FileShare.Read);

            StagedKernelStore.UpdateInstancePointer(tempRepo, "os-b", "rev-2222222", exeB2, "rev-1111111", now.AddSeconds(5));

            var ptrA = StagedKernelStore.ReadInstancePointer(tempRepo, "os-a");
            var ptrB = StagedKernelStore.ReadInstancePointer(tempRepo, "os-b");
            Assert.NotNull(ptrA);
            Assert.NotNull(ptrB);
            Assert.Equal("rev-1111111", ptrA.Revision);
            Assert.Equal(exeA1, ptrA.Instances["os-a"]);
            Assert.Equal("rev-2222222", ptrB.Revision);
            Assert.Equal(exeB2, ptrB.Instances["os-b"]);
        }
        finally
        {
            if (Directory.Exists(tempRepo))
            {
                Directory.Delete(tempRepo, recursive: true);
            }
        }
    }

    [Fact]
    public void StagedKernelStore_FindDefaultBuildOutputDirectory_ResolvesArtifactsAndPublishOutputs()
    {
        var tempRepo = Path.Combine(Path.GetTempPath(), $"intochat-artifacts-{Guid.NewGuid():N}");
        try
        {
            var releaseBin = Path.Combine(tempRepo, "artifacts", "bin", "IntoChat.OS.Kernel", "release");
            Directory.CreateDirectory(releaseBin);
            File.WriteAllText(Path.Combine(releaseBin, StagedKernelStore.KernelAssemblyName), "kernel-dll");

            Assert.Equal(releaseBin, StagedKernelStore.FindDefaultBuildOutputDirectory(tempRepo, "Release"));

            Directory.Delete(releaseBin, recursive: true);
            var publishDir = Path.Combine(tempRepo, "artifacts", "publish", "IntoChat.OS.Kernel", "release_linux-x64");
            Directory.CreateDirectory(publishDir);
            File.WriteAllText(Path.Combine(publishDir, StagedKernelStore.KernelUnixExecutableName), "native-aot");

            Assert.Equal(publishDir, StagedKernelStore.FindDefaultBuildOutputDirectory(tempRepo, "Release"));
        }
        finally
        {
            if (Directory.Exists(tempRepo))
            {
                Directory.Delete(tempRepo, recursive: true);
            }
        }
    }

    [Fact]
    public void ResolveRollingClusterInstances_MatchesSovereignMultiReplicaDefaultWhenReplicasUnset()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args =
            [
                "--IntoChatOS:Shell:Enabled=false",
                "--IntoChatOS:Ollama:AutoContainer=false",
            ],
            DisableDashboard = true,
        });

        Assert.Equal(["os-a", "os-b"], RollingKernelUpgradeExtensions.ResolveRollingClusterInstances(builder));
    }

    [Fact]
    public async Task RollingKernelUpgradeCoordinator_HappyPath_RollsOsBThenWaits8sDrainDelayAndRollsOsA()
    {
        Assert.Equal(TimeSpan.FromSeconds(8), AspireModuleHosting.DrainDelay);
        Assert.Equal(TimeSpan.FromSeconds(15), RollingKernelUpgradeCoordinator.DefaultReplicaReadyTimeout);

        var tempRepo = CreateTempStagedRepo("rev-aaaaaaa");
        try
        {
            var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 16, 2, 0, 0, TimeSpan.Zero));
            var op = new FakeRollingReplicaOperator(
                verificationReport: new CandidateVerificationReport(true, "ok", "http://127.0.0.1:5082", 100, 95, 1, 1, [], []),
                tempRepo: tempRepo,
                readySequence: [true, true]);
            var coordinator = new RollingKernelUpgradeCoordinator(op, fakeClock);

            var report = await coordinator.ExecuteAsync(
                tempRepo,
                "http://127.0.0.1:5080",
                ["os-a", "os-b"],
                candidateRevision: "rev-bbbbbbb",
                replicaTimeout: TimeSpan.FromSeconds(15),
                drainDelay: TimeSpan.Zero,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(report.Succeeded);
            Assert.False(report.RolledBack);
            Assert.True(report.OsATouched);
            Assert.Equal("rev-bbbbbbb", report.TargetRevision);
            Assert.Equal(["os-b", "os-a"], op.RestartedInstances);
            Assert.Equal(["os-b", "os-a"], op.ProbedInstances);

            var ptrA = StagedKernelStore.ReadInstancePointer(tempRepo, "os-a");
            var ptrB = StagedKernelStore.ReadInstancePointer(tempRepo, "os-b");
            Assert.Equal("rev-bbbbbbb", ptrA?.Revision);
            Assert.Equal("rev-bbbbbbb", ptrB?.Revision);
        }
        finally
        {
            Directory.Delete(tempRepo, recursive: true);
        }
    }

    [Fact]
    public async Task RollingKernelUpgradeCoordinator_RevertsOsBAndRestartsItWhenOsBFailsWithin15sLeavingOsAUntouched()
    {
        var tempRepo = CreateTempStagedRepo("rev-aaaaaaa");
        try
        {
            var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 16, 2, 0, 0, TimeSpan.Zero));
            // Probe #1 (os-b on new rev) fails; Probe #2 (os-b after rollback to rev-aaaaaaa) succeeds.
            var op = new FakeRollingReplicaOperator(
                verificationReport: new CandidateVerificationReport(true, "ok", "http://127.0.0.1:5082", 98, 95, 1, 1, [], []),
                tempRepo: tempRepo,
                readySequence: [false, true]);
            var coordinator = new RollingKernelUpgradeCoordinator(op, fakeClock);

            var report = await coordinator.ExecuteAsync(
                tempRepo,
                "http://127.0.0.1:5080",
                ["os-a", "os-b"],
                candidateRevision: "rev-bad9999",
                replicaTimeout: TimeSpan.FromSeconds(15),
                drainDelay: TimeSpan.Zero,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(report.Succeeded);
            Assert.True(report.RolledBack);
            Assert.False(report.OsATouched);
            Assert.Equal("rev-aaaaaaa", report.PreviousRevision);
            Assert.Equal(["os-b", "os-b"], op.RestartedInstances);
            Assert.DoesNotContain("os-a", op.RestartedInstances);

            var ptrA = StagedKernelStore.ReadInstancePointer(tempRepo, "os-a");
            var ptrB = StagedKernelStore.ReadInstancePointer(tempRepo, "os-b");
            Assert.Equal("rev-aaaaaaa", ptrA?.Revision);
            Assert.Equal("rev-aaaaaaa", ptrB?.Revision);
        }
        finally
        {
            Directory.Delete(tempRepo, recursive: true);
        }
    }

    [Fact]
    public async Task RollingKernelUpgradeCoordinator_AbortsBeforeStagingWhenCandidateScoreBelowBaseline()
    {
        var tempRepo = CreateTempStagedRepo("rev-aaaaaaa");
        try
        {
            var op = new FakeRollingReplicaOperator(
                verificationReport: new CandidateVerificationReport(false, "fail", "http://127.0.0.1:5082", 80, 95, 1, 1, [], ["Score regressed"]),
                tempRepo: tempRepo,
                readySequence: []);
            var coordinator = new RollingKernelUpgradeCoordinator(op);

            var report = await coordinator.ExecuteAsync(
                tempRepo,
                "http://127.0.0.1:5080",
                ["os-a", "os-b"],
                candidateRevision: "rev-lowscore",
                drainDelay: TimeSpan.Zero,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(report.Succeeded);
            Assert.False(report.RolledBack);
            Assert.False(report.OsATouched);
            Assert.Empty(op.RestartedInstances);
            Assert.Equal(0, op.StageCount);
        }
        finally
        {
            Directory.Delete(tempRepo, recursive: true);
        }
    }

    [Fact]
    public void CommandPolicy_AllowsGovernedRollKernelOnlyForPersonOrVerifiedSelfUpgradeLeaseWhileKeepingSuicideGuard()
    {
        var commands = new[]
        {
            new AspireCommand(CommandPolicy.RollKernelCommand, "Roll kernel", null, true, null, false),
            new AspireCommand(KnownResourceCommands.RestartCommand, "Restart", null, true, null, false),
        };
        var gatewayResource = new AspireResource(
            "os-gateway",
            "Container",
            null,
            [new AspireInstanceView("os-gateway", "Running", "Healthy", [], null, null, commands)]);
        var kernelReplica = new AspireResource(
            "os-a",
            "Project",
            null,
            [new AspireInstanceView("os-a", "Running", "Healthy", [], null, null, commands)]);
        var topology = new RuntimeTopology(true, [gatewayResource, kernelReplica]);

        // Unleased agent requesting restart on os-a is still blocked by KernelNames.IsSelfLive suicide guard.
        var agentRestart = CommandPolicy.Evaluate(topology, isDirectPerson: false, "os-a", KnownResourceCommands.RestartCommand, "os-a", [], verifiedSelfUpgradeLease: false);
        var restartRefusal = Assert.IsType<RefuseCommand>(agentRestart);
        Assert.Equal(RefusalReasons.Self, restartRefusal.Reason);

        // Unleased agent requesting roll-kernel on os-gateway is refused.
        var agentUnleasedRoll = CommandPolicy.Evaluate(topology, isDirectPerson: false, "os-gateway", CommandPolicy.RollKernelCommand, "os-a", [], verifiedSelfUpgradeLease: false);
        var rollRefusal = Assert.IsType<RefuseCommand>(agentUnleasedRoll);
        Assert.Equal(RefusalReasons.Self, rollRefusal.Reason);

        // Agent WITH verified self-upgrade lease requesting roll-kernel is allowed!
        var agentLeasedRoll = CommandPolicy.Evaluate(topology, isDirectPerson: false, "os-gateway", CommandPolicy.RollKernelCommand, "os-a", [], verifiedSelfUpgradeLease: true);
        Assert.IsType<AllowCommandNow>(agentLeasedRoll);

        // Direct person requesting roll-kernel is allowed immediately.
        var personRoll = CommandPolicy.Evaluate(topology, isDirectPerson: true, "os-gateway", CommandPolicy.RollKernelCommand, "os-a", [], verifiedSelfUpgradeLease: false);
        Assert.IsType<AllowCommandNow>(personRoll);
    }

    [Fact]
    public void CandidateReportSelfUpgradeLeaseVerifier_ValidatesLeaseAndPassingVerificationReport()
    {
        var tempRepo = Path.Combine(Path.GetTempPath(), $"intochat-lease-{Guid.NewGuid():N}");
        try
        {
            var reportDir = Path.Combine(tempRepo, "artifacts", "candidate-verification");
            Directory.CreateDirectory(reportDir);
            var reportPath = Path.Combine(reportDir, "report.json");
            File.WriteAllText(
                reportPath,
                """{"passed":true,"candidateScore":100,"baselineScore":96}""");
            var fixedNow = new DateTimeOffset(2026, 12, 16, 2, 0, 0, TimeSpan.Zero);
            File.SetLastWriteTimeUtc(reportPath, fixedNow.UtcDateTime);

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["IntoChatOS:Repositories:os"] = tempRepo,
                    ["IntoChatOS:Aspire:SelfUpgradeLease"] = "lease-valid-123",
                })
                .Build();

            var verifier = new CandidateReportSelfUpgradeLeaseVerifier(config, new FakeTimeProvider(fixedNow));
            Assert.True(verifier.HasVerifiedLease(new DigitalBrain.BrainId("self-upgrader"), "os-gateway", CommandPolicy.RollKernelCommand));
            Assert.False(verifier.HasVerifiedLease(new DigitalBrain.BrainId("self-upgrader"), "os-a", KnownResourceCommands.RestartCommand));
        }
        finally
        {
            if (Directory.Exists(tempRepo))
            {
                Directory.Delete(tempRepo, recursive: true);
            }
        }
    }

    private static string CreateTempStagedRepo(string initialRevision)
    {
        var tempRepo = Path.Combine(Path.GetTempPath(), $"intochat-roll-{Guid.NewGuid():N}");
        var now = new DateTimeOffset(2026, 12, 16, 1, 0, 0, TimeSpan.Zero);
        foreach (var inst in new[] { "os-a", "os-b" })
        {
            var dir = StagedKernelStore.InstanceRevisionDirectory(tempRepo, initialRevision, inst);
            Directory.CreateDirectory(dir);
            var bin = Path.Combine(dir, "IntoChat.OS.Kernel.dll");
            File.WriteAllText(bin, $"{initialRevision}-{inst}");
            StagedKernelStore.UpdateInstancePointer(tempRepo, inst, initialRevision, bin, null, now);
        }

        return tempRepo;
    }

    private sealed class FakeRollingReplicaOperator(
        CandidateVerificationReport verificationReport,
        string tempRepo,
        IReadOnlyList<bool> readySequence) : IRollingReplicaOperator
    {
        private int _probeIndex;

        public int StageCount { get; private set; }
        public List<string> RestartedInstances { get; } = [];
        public List<string> ProbedInstances { get; } = [];

        public Task<CandidateVerificationReport> VerifyCandidateAsync(string repoRoot, CancellationToken ct)
            => Task.FromResult(verificationReport);

        public Task<IReadOnlyDictionary<string, string>> StageRevisionAsync(
            string repoRoot,
            string revision,
            IReadOnlyList<string> instances,
            CancellationToken ct)
        {
            StageCount++;
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var inst in instances)
            {
                var dir = StagedKernelStore.InstanceRevisionDirectory(tempRepo, revision, inst);
                Directory.CreateDirectory(dir);
                var bin = Path.Combine(dir, "IntoChat.OS.Kernel.dll");
                File.WriteAllText(bin, $"{revision}-{inst}");
                dict[inst] = bin;
            }

            return Task.FromResult<IReadOnlyDictionary<string, string>>(dict);
        }

        public Task<bool> RestartInstanceAsync(string instanceName, CancellationToken ct)
        {
            RestartedInstances.Add(instanceName);
            return Task.FromResult(true);
        }

        public Task<bool> AwaitInstanceReadyAndScorecardAsync(
            string gatewayBaseUrl,
            string instanceName,
            TimeSpan timeout,
            CancellationToken ct)
        {
            ProbedInstances.Add(instanceName);
            var idx = _probeIndex++;
            var ok = idx < readySequence.Count && readySequence[idx];
            return Task.FromResult(ok);
        }
    }
}
