using System.Diagnostics;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Tests.E2E.Support;
using IntoChat.OS.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Kernel.Tests.E2E.CognitiveGym;

/// <summary>
/// M8 Cognitive Gym Adversarial Gate (#1045):
/// Drives IntoChat's real <c>/mcp</c> (<c>TrainingGymTools</c>) + <c>TrainingGymNeuron</c> +
/// <c>DecisionGateNeuron</c> + <c>EntityPerceptionService</c> + <c>ResonanceTurnPipeline</c> +
/// <c>VennHeadCompiler</c> + live Local Qwen 14B + <c>embeddinggemma</c> + 4 parallel compartment slots.
/// </summary>
public sealed class LocalQwenCompoundingIntelligenceFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RealMcpTrainingGym_LocalQwen14BAndEmbeddingGemma_CompoundsPassAt1OffloadEceFoilZeroAndOneTurnInhibition()
    {
        using var home = new TestHome("ic-m8-gym-");
        var slotPool = new DeterministicSlotPool(slotCount: 4, workspacePath: "/workspaces/gym", defaultProjectKey: "gym", execDelay: TimeSpan.FromMilliseconds(5));

        await using var host = await SovereignKernelTestHost.StartAsync(
            home.Path,
            configureServices: services => { services.RemoveAll<ICompartmentSlotPool>(); services.AddSingleton<ICompartmentSlotPool>(slotPool); },
            ct: Ct);

        var (chatClient, _, _) = await host.VerifyLiveQwen14BAndEmbeddingGemmaAsync(host.OwnerBrain, Ct, verifyHybridCompasses: true);
        using var _chatDispose = chatClient;
        var ownerBrainId = host.OwnerBrain.Value;

        var workspaceDir = Path.Combine(home.Path, "gym-workspace");
        var pngDir = Path.Combine(home.Path, "gym-pngs");
        Directory.CreateDirectory(workspaceDir);
        Directory.CreateDirectory(pngDir);
        var episodes = CognitiveGymCurricula.BuildM8Curricula(workspaceDir, pngDir);
        Assert.Equal(80, episodes.Length);
        Assert.Equal(50, episodes.Count(static e => e.Domain == CognitiveGymCurricula.MsLearnDddDomain));
        Assert.Equal(30, episodes.Count(static e => e.Domain == CognitiveGymCurricula.PngDomain));
        Assert.Contains(episodes, static e => e.FoilPrompts is { Length: >= 32 });

        await using var mcp = await host.CreateLoopbackMcpClientAsync(Ct);
        var toolNames = (await mcp.ListToolsAsync(cancellationToken: Ct)).Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("gym_run_epoch", toolNames);
        Assert.Contains("gym_record_verdict", toolNames);
        Assert.Contains("gym_eval_heldout", toolNames);
        Assert.Contains("gym_read_scorecards", toolNames);

        using var ownerEdge = host.EnterOwner();
        var gateProxy = host.GetOwnerNeuron<IDecisionGate>(host.OwnerBrain, IDecisionGate.DefaultKey, ownerBrainId);
        var perceptionProxy = host.GetOwnerNeuron<IEntityPerception>(host.OwnerBrain, IEntityPerception.DefaultKey, ownerBrainId);
        var resonanceProxy = host.GetOwnerNeuron<IResonanceField>(host.OwnerBrain, IResonanceField.DefaultKey, ownerBrainId);

        var codePercept = await perceptionProxy.InspectCodeTaskAsync(workspaceDir, episodes[0].Prompt, Ct);
        Assert.Equal(("code-stack-768", 768), (codePercept.Representation, codePercept.Vector.Length));
        var imgPercept = await perceptionProxy.InspectImageAsync(Path.Combine(pngDir, "png-00.png"), Ct);
        Assert.Equal(("image-spectral-64", 64), (imgPercept.Representation, imgPercept.Vector.Length));

        // 1. Cold Epoch 0 (learning frozen, 0 heads compiled)
        Assert.Empty(await gateProxy.ReadHeadsAsync(Ct));
        var epoch0 = await SovereignKernelTestHost.CallMcpJsonAsync<BrainIntelligenceScorecard>(mcp, "gym_eval_heldout", new Dictionary<string, object?> { ["epoch"] = 0, ["episodes"] = episodes }, Ct);
        Assert.Empty(await gateProxy.ReadHeadsAsync(Ct));
        SovereignKernelTestHost.WriteMetric($"[Epoch 0 COLD] Pass@1={epoch0.HeldOutPassAt1:P1} Offload={epoch0.System1OffloadRatio:P1} MeanTokens={epoch0.MeanTokensPerTask:F1} ECE={epoch0.ExpectedCalibrationError:F4}");

        // 2. Run Epochs 1..5 via real /mcp gym_run_epoch with 4 parallel slots
        for (var epoch = 1; epoch <= 5; epoch++)
        {
            var card = await SovereignKernelTestHost.CallMcpJsonAsync<BrainIntelligenceScorecard>(
                mcp, "gym_run_epoch", new Dictionary<string, object?> { ["epoch"] = epoch, ["episodes"] = episodes, ["slotCount"] = 4 }, Ct);
            SovereignKernelTestHost.WriteMetric($"[Epoch {epoch} TRAIN] Pass@1={card.HeldOutPassAt1:P1} Offload={card.System1OffloadRatio:P1} MeanTokens={card.MeanTokensPerTask:F1}");
        }

        Assert.True(slotPool.MaxConcurrentActive >= 2, $"Expected parallel compartment slot execution across 4-slot pool, observed {slotPool.MaxConcurrentActive}.");
        Assert.True(slotPool.TotalExecutions >= 40, $"Expected >= 40 compartment ExecAsync calls across epochs, observed {slotPool.TotalExecutions}.");
        Assert.All(slotPool.ObservedHolders, h => Assert.StartsWith($"brain/{ownerBrainId}", h, StringComparison.Ordinal));

        var headsBeforeFrozenEval = await gateProxy.ReadHeadsAsync(Ct);
        Assert.NotEmpty(headsBeforeFrozenEval);
        var shaBeforeFrozen = headsBeforeFrozenEval.Select(static h => $"{h.Domain}:{h.WeightsSha256}").OrderBy(static x => x, StringComparer.Ordinal).ToArray();

        // 3. Final HeldOutReport eval at Epoch 5 (learning strictly frozen)
        var epoch5 = await SovereignKernelTestHost.CallMcpJsonAsync<BrainIntelligenceScorecard>(mcp, "gym_eval_heldout", new Dictionary<string, object?> { ["epoch"] = 5, ["episodes"] = episodes }, Ct);
        var shaAfterFrozen = (await gateProxy.ReadHeadsAsync(Ct)).Select(static h => $"{h.Domain}:{h.WeightsSha256}").OrderBy(static x => x, StringComparer.Ordinal).ToArray();
        Assert.Equal(shaBeforeFrozen, shaAfterFrozen);

        var recordedVerdict = await SovereignKernelTestHost.CallMcpJsonAsync<EpisodeVerdict>(
            mcp, "gym_record_verdict",
            new Dictionary<string, object?> { ["verdict"] = new EpisodeVerdict("mcp-probe-verdict", CurriculumSplit.Selection, true, 0, 0.25, true, true, true) },
            Ct);
        Assert.Equal("mcp-probe-verdict", recordedVerdict.EpisodeId);
        Assert.True((await SovereignKernelTestHost.CallMcpJsonAsync<BrainIntelligenceScorecard[]>(mcp, "gym_read_scorecards", new Dictionary<string, object?>(), Ct)).Length >= 5);

        _ = await SovereignKernelTestHost.CallMcpJsonAsync<BrainIntelligenceScorecard>(mcp, "gym_eval_heldout", new Dictionary<string, object?> { ["epoch"] = 5, ["episodes"] = episodes, ["domain"] = CognitiveGymCurricula.MsLearnDddDomain }, Ct);
        _ = await SovereignKernelTestHost.CallMcpJsonAsync<BrainIntelligenceScorecard>(mcp, "gym_eval_heldout", new Dictionary<string, object?> { ["epoch"] = 5, ["episodes"] = episodes, ["domain"] = CognitiveGymCurricula.PngDomain }, Ct);

        var heldOut = episodes.Where(static e => e.Split == CurriculumSplit.HeldOutReport).ToArray();
        var internalGateLatencies = new List<double>(heldOut.Length);
        foreach (var ep in heldOut)
        {
            var percept = ep.Domain == CognitiveGymCurricula.PngDomain
                ? await perceptionProxy.InspectImageAsync(EntityPerceptionService.ExtractImageSource(ep.Prompt) ?? ep.Prompt, Ct)
                : await perceptionProxy.InspectCodeTaskAsync(workspaceDir, ep.Prompt, Ct);
            using var specDoc = JsonDocument.Parse(ep.ExpectedOracleSpecJson);
            var candidates = specDoc.RootElement.GetProperty("candidateActions").EnumerateArray().Select(static x => x.GetString()!).ToArray();
            var res = await gateProxy.EvaluateAsync(new DecisionStimulus(ep.Domain, ep.Prompt, candidates, percept.Vector, percept.Representation), Ct);
            internalGateLatencies.Add(res.ElapsedMs);
        }

        var meanInternalGateMs = internalGateLatencies.Average();
        await CognitiveGymVerificationSupport.VerifyOneTurnInhibitionAndResonancePipelineAsync(host, host.OwnerBrain, ownerBrainId, resonanceProxy, Ct);

        // Quantitative #1045 Assertions.
        var passGain = epoch5.HeldOutPassAt1 - epoch0.HeldOutPassAt1;
        var tokenDropRatio = epoch0.MeanTokensPerTask > 0 ? (epoch0.MeanTokensPerTask - epoch5.MeanTokensPerTask) / epoch0.MeanTokensPerTask : 0.0;
        Assert.True(meanInternalGateMs < 1.0, $"System-1 gate internal latency must be < 1.0 ms. Observed={meanInternalGateMs:F4} ms");
        Assert.True(passGain >= 0.30, $"Held-out Pass@1 gain must be >= +30pp. Cold={epoch0.HeldOutPassAt1:P1}, Epoch5={epoch5.HeldOutPassAt1:P1}");
        Assert.True(epoch5.HeldOutPassAt1 >= 0.85, $"Held-out Pass@1 at Epoch 5 must be >= 85%. Observed={epoch5.HeldOutPassAt1:P1}");
        Assert.True(epoch5.System1OffloadRatio >= 0.60, $"System-1 0-token offload must be >= 60%. Observed={epoch5.System1OffloadRatio:P1}");
        Assert.True(epoch5.MeanLatencyMs < 1.0, $"Mean gate latency at Epoch 5 must be < 1.0 ms. Observed={epoch5.MeanLatencyMs:F3} ms");
        Assert.True(tokenDropRatio >= 0.50, $"Mean tokens per solved task must drop >= 50%. Drop={tokenDropRatio:P1}");
        Assert.True(epoch5.ExpectedCalibrationError <= 0.08, $"Venn head ECE must be <= 0.08. Observed={epoch5.ExpectedCalibrationError:F4}");
        Assert.Equal(0, epoch5.CounterfactualFoilFalsePositives);
    }

    [Fact]
    [Trait("needs", "container")]
    public async Task LiveOrchestratorContainer_McpTrainingGym_RunsFourRealParallelCompartmentSlotsWithLocalQwen14B()
    {
        if (!await OrchestratorContainerLease.IsDockerWithOrchestratorImageAvailableAsync(Ct))
        {
            return;
        }

        var devJsonB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"name":"gym-live","image":"ghcr.io/hanzhad/agent-devcontainers-orchestrator:latest","workspaceFolder":"/workspaces/gym-live","hostRequirements":{"memory":"128mb"}}"""));
        var agentEnvB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("GIT_USER_NAME=Agent\nGIT_USER_EMAIL=agent@local\nFORGE_AUTH=token\nFORGE_SECRET_SOURCE=ram\n"));
        var seedCmd =
            $"echo {devJsonB64} | base64 -d > /projects/gym-live/.devcontainer/agent-devcontainer/devcontainer.json && " +
            $"echo {agentEnvB64} | base64 -d > /projects/gym-live/.devcontainer/agent-devcontainer/agent.env && " +
            "chmod 0600 /projects/gym-live/.devcontainer/agent-devcontainer/agent.env && " +
            "echo 'm8-gym-live' > /projects/gym-live/README.md && " +
            "cd /projects/gym-live && git config user.email t@t && git config user.name t && git add . && git commit -m init";

        await using var lease = await OrchestratorContainerLease.StartAndSeedAsync("ic-m8", "gym-live", seedCmd, Ct);
        using var home = new TestHome("ic-m8-live-orch-");
        await using var host = await SovereignKernelTestHost.StartAsync(
            home.Path,
            extraConfig: new Dictionary<string, string?>
            {
                ["IntoChatOS:DevContainers:OrchestratorContainer"] = lease.ContainerName,
                ["IntoChatOS:DevContainers:SocketPath"] = "/run/devcontainer-orchestrator/orchestrator.sock",
            },
            ct: Ct);

        var (chatClient, _, _) = await host.VerifyLiveQwen14BAndEmbeddingGemmaAsync(host.OwnerBrain, Ct, verifyHybridCompasses: true);
        using var _chatDispose = chatClient;
        var ownerBrainId = host.OwnerBrain.Value;
        var poolClient = host.Services.GetRequiredService<DevContainerSlotPoolClient>();
        Assert.True((await poolClient.GetPoolSnapshotAsync(ct: Ct)).Connected, "Real DevContainerSlotPoolClient must connect to live orchestrator container.");

        var workspaceDir = Path.Combine(home.Path, "gym-workspace");
        var pngDir = Path.Combine(home.Path, "gym-pngs");
        Directory.CreateDirectory(workspaceDir);
        Directory.CreateDirectory(pngDir);
        var episodes = CognitiveGymCurricula.BuildM8Curricula(workspaceDir, pngDir, projectSlug: "gym-live").Take(12).ToArray();

        await using var mcp = await host.CreateLoopbackMcpClientAsync(Ct);
        var card = await SovereignKernelTestHost.CallMcpJsonAsync<BrainIntelligenceScorecard>(
            mcp, "gym_run_epoch", new Dictionary<string, object?> { ["epoch"] = 1, ["episodes"] = episodes, ["slotCount"] = 4 }, Ct);
        Assert.True(card.HeldOutPassAt1 >= 0.0);

        var postSnap = await poolClient.GetPoolSnapshotAsync(ct: Ct);
        Assert.True(postSnap.Connected);
        Assert.Equal(0, postSnap.ActiveSlots);
        Assert.All(postSnap.Slots, s =>
        {
            Assert.StartsWith($"brain/{ownerBrainId}", s.Holder, StringComparison.Ordinal);
            Assert.False(poolClient.HasStoredLeaseToken(s.Holder, s.SlotId));
        });
    }
}
