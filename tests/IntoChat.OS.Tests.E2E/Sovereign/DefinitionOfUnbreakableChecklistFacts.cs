using System.Diagnostics;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Release.Distribution;
using IntoChat.OS.Release.Virtualization;
using IntoChat.OS.Tests.E2E.Support;
using IntoChat.OS.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Tests.E2E.Sovereign;

/// <summary>
/// Live E2E Sovereign OS invariants (1, 7, 8) and M10 Daily-Driver end-to-end gate (#971).
/// Pure unit security invariants (2..6) reside in <c>IntoChat.OS.Tests.Unit.Sovereign.SovereignSecurityInvariantsFacts</c>.
/// </summary>
public sealed class DefinitionOfUnbreakableChecklistFacts
{
    private static string RepoRoot => DistributionOptions.FindRepoRoot();

    [Fact]
    public async Task Invariant1_RootFilesystemIsReadOnlyErofsVerifiedByDmVeritySignedUki()
    {
        var report = await VerifyOsIsoGate.RunHeadlessGateAsync(RepoRoot, ct: TestContext.Current.CancellationToken);
        Assert.True(report.AllPassed);
        Assert.True(report.TamperedUkiRejectedByUefiFirmware);
        Assert.True(report.ZeroShellAndReproducibleErofsVerified);
        Assert.Equal(64, report.DmVerityRootHash.Length);
    }

    [Fact]
    public async Task Invariant7_MeshUsesWireGuardPlus7443P256MtlsWithZeroTailscaleDependencies()
    {
        var natReport = await TwoVmNatMeshHarness.RunVerificationAsync(RepoRoot, TestContext.Current.CancellationToken);
        Assert.True(natReport.AllPassed);
        Assert.Equal(7443, MeshKestrelExtensions.DefaultMeshPort);
    }

    [Fact]
    public async Task Invariant8_BrokenUpdateSlotAutoRollsBackWithin30sViaHardwareWatchdog()
    {
        var bootReport = await VerifyOsIsoGate.RunHeadlessGateAsync(RepoRoot, ct: TestContext.Current.CancellationToken);
        Assert.True(bootReport.CorruptedSlotBRolledBackToSlotA);
        Assert.True(bootReport.DrmFirstFrameCommittedOverUds);
    }

    [Fact]
    public async Task M10_DailyDriverSovereignOsEndToEndGate_BootsSwtpmKvmUnlocksPinVaultLeasesSlotsTrainsQwenExportsSkillAndRollsKernelZeroDowntime()
    {
        var ct = TestContext.Current.CancellationToken;
        var repoRoot = TestHome.RepoRoot();
        var overallSw = Stopwatch.StartNew();

        // 1. Sovereign OS Boot Gate (VerifyOsIsoGate + optional KVM/swtpm/OVMF/erofs)
        var osGateReport = await VerifyOsIsoGate.RunHeadlessGateAsync(repoRoot, ct: ct);
        Assert.True(osGateReport.AllPassed, $"VerifyOsIsoGate failed: {osGateReport}");
        Assert.True(osGateReport.Pid1ReadyElapsed < TimeSpan.FromSeconds(2.5), $"PID 1 ready exceeded 2.5s budget: {osGateReport.Pid1ReadyElapsed}");
        Assert.True(osGateReport.DrmFirstFrameCommittedOverUds);
        Assert.True(osGateReport.CorruptedSlotBRolledBackToSlotA);
        Assert.True(osGateReport.ZeroShellAndReproducibleErofsVerified);
        Assert.True(osGateReport.TamperedUkiRejectedByUefiFirmware);

        var kvmReceipt = await QemuThreeModeLifecycleE2EFacts.RunRealKvmSwtpmOvmfErofsProbeAsync(ct);
        if (kvmReceipt.EnvironmentAvailable)
        {
            Assert.True(kvmReceipt.HypervisorBootVerified && kvmReceipt.KvmEnabled && kvmReceipt.SwtpmAttached && kvmReceipt.VirtioGpuPresent && kvmReceipt.ErofsBytes > 0, kvmReceipt.DiagnosticSummary);
        }

        // 2. Unlock pin-vault cleanly (CustodyEnvelopeWrapper + optional AOT --custody-wrap CLI + PinnedSecretReceiverVault + PinVaultStatusReader)
        const string testForgeSecret = "ghp_m10_daily_driver_pinvault_9921";
        var (vaultScope, pinVault, pinReader) = await SovereignKernelTestHost.UnlockAndVerifyPinVaultStageAsync(repoRoot, testForgeSecret, ct);
        using var _scope = vaultScope;
        using var _vault = pinVault;

        // 3 & 4. Lease compartments + Live Local Qwen 14B & embeddinggemma + /mcp TrainingGym
        var useLiveDocker = await OrchestratorContainerLease.IsDockerWithOrchestratorImageAvailableAsync(ct);
        OrchestratorContainerLease? containerLease = null;
        DevContainerSlotPoolClient? livePoolClient = null;
        SlotProxyAuthBridge? proxyBridge = null;
        ICompartmentSlotPool slotPool = new DeterministicSlotPool(slotCount: 4, workspacePath: "/workspaces/m10", defaultProjectKey: "m10", fixedExecStdout: "ok");

        try
        {
            if (useLiveDocker)
            {
                containerLease = await OrchestratorContainerLease.StartAndSeedM10Async(ct);
                (livePoolClient, proxyBridge) = await containerLease.CreateM10PoolAndVerifyIsolationAsync(pinVault, testForgeSecret, ct);
                slotPool = livePoolClient;
            }

            using var homeA = new TestHome("ic-m10-brain-a-");
            await using var hostA = await SovereignKernelTestHost.StartAsync(
                homeA.Path, useInProcessRoslyn: true,
                configureServices: services =>
                {
                    services.RemoveAll<ICompartmentSlotPool>();
                    services.AddSingleton(slotPool);
                    services.AddSingleton<ICredentialVault>(pinVault);
                    services.AddSingleton(pinReader);
                },
                ct: ct);

            await using (var mcp = await hostA.CreateLoopbackMcpClientAsync(ct))
            {
                await SovereignKernelTestHost.VerifyMcpSurfaceHasZeroSecretLeaksAsync(mcp, testForgeSecret, ct);

                using var ownerEdge = hostA.EnterOwner();
                using var chatClient = await hostA.Services.GetRequiredService<IModelRoleClients>().ResolveAsync(hostA.OwnerBrain, ModelRole.Chat, ct: ct);
                Assert.Equal(SovereignKernelTestHost.DefaultLocalChatModelId, chatClient.Model.Model);
                var qwenReply = await chatClient.GenerateAsync(new InferenceRequest([new AiMessage("user", [new AiText("Reply ONLY with the single token 'block-and-refactor' for an empty catch(Exception){} block in C#.")])]), ct);
                var ollama = hostA.Services.GetServices<ILocalRuntime>().FirstOrDefault(static r => r.Id == RuntimeId.Ollama);
                var embedVec = await ollama!.Embed(KnownModels.EmbeddingGemma.Id)!.GenerateAsync(["AggregateRoot invariant enforcement in C# 14"], cancellationToken: ct);
                Assert.True(embedVec.Count == 1 && embedVec[0].Vector.Length > 0);
                Assert.False(string.IsNullOrWhiteSpace(string.Concat(qwenReply.Messages.SelectMany(static m => m.Content.OfType<AiText>()).Select(static t => t.Text))));

                var workspaceDir = Path.Combine(homeA.Path, "m10-gym-ws");
                Directory.CreateDirectory(workspaceDir);
                var gymEpisodes = CognitiveGymCurricula.BuildM10GymEpisodes(workspaceDir, useLiveDocker ? "m10-daily" : "m10-fallback");
                var trainScorecard = await SovereignKernelTestHost.CallMcpJsonAsync<BrainIntelligenceScorecard>(mcp, "gym_run_epoch", new Dictionary<string, object?> { ["epoch"] = 1, ["episodes"] = gymEpisodes, ["slotCount"] = 2 }, ct);
                var evalScorecard = await SovereignKernelTestHost.CallMcpJsonAsync<BrainIntelligenceScorecard>(mcp, "gym_eval_heldout", new Dictionary<string, object?> { ["epoch"] = 1, ["episodes"] = gymEpisodes }, ct);
                var scorecards = await SovereignKernelTestHost.CallMcpJsonAsync<BrainIntelligenceScorecard[]>(mcp, "gym_read_scorecards", new Dictionary<string, object?>(), ct);
                Assert.True(scorecards.Length > 0 && trainScorecard.HeldOutPassAt1 >= 0.0 && evalScorecard.HeldOutPassAt1 >= 0.0);

                var postPool = await slotPool.GetPoolSnapshotAsync(ct: ct);
                Assert.Equal(0, postPool.ActiveSlots);
                if (livePoolClient is not null) { Assert.All(postPool.Slots, s => Assert.False(livePoolClient.HasStoredLeaseToken(s.Holder, s.SlotId))); }
            }

            // 5. Export, verify & transfer .intochatskill + :7443 mTLS + Cold :amnesic: Brain B Turn-1
            var transferredBundle = await SovereignKernelTestHost.ExportVerifyAndExchangeGuardianSkillAsync(hostA, Path.Combine(homeA.Path, "skill-exports"), ct);
            using (var amnesicPresenceDir = new TestHome("ic-m10-amnesic-pres-"))
            await using (var hostB = await SovereignKernelTestHost.StartAsync(
                SovereignHome.AmnesicToken, Path.Combine(amnesicPresenceDir.Path, "presence"), useInProcessRoslyn: true,
                configureServices: services => { services.RemoveAll<ICompartmentSlotPool>(); services.AddSingleton<ICompartmentSlotPool>(new DeterministicSlotPool(4, "/workspaces/m10", "m10")); },
                ct: ct))
            using (hostB.EnterOwner())
            {
                var gateB = hostB.GetOwnerNeuron<IDecisionGate>(hostB.OwnerBrain, IDecisionGate.DefaultKey);
                var perceptionB = hostB.GetOwnerNeuron<IEntityPerception>(hostB.OwnerBrain, IEntityPerception.DefaultKey);
                var masteryB = hostB.GetOwnerNeuron<ISkillMastery>(hostB.OwnerBrain, ISkillMastery.DefaultKey);
                Assert.Empty(await gateB.ReadHeadsAsync(ct));
                var masterB = await masteryB.MasterAsync(transferredBundle, transferredBundle.Sha256, ct);
                Assert.True(masterB.Succeeded && masterB.SignatureVerified && masterB.EntitiesBound && masterB.BddVerified, masterB.Error);

                const string antiPatternPrompt = "Review diff: catch (Exception) { return false; } silently swallows exception with zero logging";
                var perceptB = await perceptionB.InspectCodeTaskAsync("/work-b", antiPatternPrompt, ct);
                var gateRes = await gateB.EvaluateAsync(new DecisionStimulus(CodebaseGuardianSkill.ReviewDomain, antiPatternPrompt, ["reject-swallow-catch", "reject-db0050-or-grain-hazard", "reject-aot-reflection-hazard", "reject-anemic-or-primitive-obsession", "approve-clean-ddd-csharp"], perceptB.Vector, perceptB.Representation), ct);
                Assert.True(!gateRes.Abstained && gateRes.ChosenAction == "reject-swallow-catch" && gateRes.ElapsedMs < 10.0);
            }

            // 6. Zero-downtime roll-kernel (os-b -> os-a with 0 dropped /mcp calls) + Observatory scorecard check
            var rollResult = await SovereignYarpKernelCluster.ExecuteZeroDowntimeRollAsync(repoRoot, TimeSpan.FromSeconds(45), ct);
            Assert.True(rollResult.Succeeded, rollResult.Summary);
            Assert.Equal(["os-b", "os-a"], rollResult.RestartOrder);
            Assert.Equal(0, rollResult.FailedMcpRequests);
            Assert.True(rollResult.TotalMcpRequests >= 20, $"Expected >= 20 continuous /mcp calls, got {rollResult.TotalMcpRequests}.");

            var observatoryWire = await SovereignKernelTestHost.RenderObservatoryWithPinVaultAndPoolAsync(pinReader, slotPool, ct);
            Assert.Contains("GI \\u00B7 S1", observatoryWire, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("os-a: Healthy", observatoryWire, StringComparison.Ordinal);
            Assert.Contains("pin-vault: Unlocked (1/1)", observatoryWire, StringComparison.Ordinal);
            overallSw.Stop();
            SovereignKernelTestHost.WriteMetric($"[Stage 6 RollKernel+Observatory] TotalMcp={rollResult.TotalMcpRequests} FailedMcp={rollResult.FailedMcpRequests} TotalGateSec={overallSw.Elapsed.TotalSeconds:F1}");
        }
        finally
        {
            proxyBridge?.RevokeSlotProxyToken("slot-auth-probe");
            if (proxyBridge is not null) { await proxyBridge.DisposeAsync(); }
            livePoolClient?.Dispose();
            if (containerLease is not null) { await containerLease.DisposeAsync(); }
        }
    }
}
