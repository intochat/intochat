using IntoChat.OS.Kernel.Mcp.Tools;
using static IntoChat.OS.Kernel.Tests.E2E.Scenarios.BrainTraining.BrainTrainingMcpHarness;

namespace IntoChat.OS.Kernel.Tests.E2E.Scenarios.BrainTraining;

public sealed class BrainKnowledgeMergerScenariosFacts
{
    [Fact]
    public async Task T21_MergeInstallsKnowledgePackAndExecutesReasoningCircuit()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t21");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "good", ct);
        _ = await MountAsync(client, brainId, Echo, "deadend", ct);
        _ = await ConnectSynapseAsync(client, brainId, "pin-dead", "*", null, Echo, "deadend", mode: "pin", ct: ct);

        var packJson = SerializeInputs(
            new BrainSynapseInputDto("pde-good", "*", null, Echo, "good", 0.80f, 0f, true, "training", "scicomp/pde-v1"),
            new BrainSynapseInputDto("pde-guard", "*", null, Echo, "deadend", -0.90f, 0f, false, "training", "scicomp/pde-v1"));

        var merged = await MergeKnowledgeAsync(client, brainId, "scicomp/pde-v1", packJson, "PreferPersonalDelta", "merge", ct);
        Assert.Equal(2, merged.AddedCount);

        var prop = await PropagateAsync(client, brainId, "training", "ch21", "pde-solve", ct: ct);
        var reply = Assert.Single(prop.Impulses, static i => i.SignalType == "BrainReplySignal");
        Assert.Contains("good", reply.Source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task T22_UpstreamPackUpgradePreservesLocalLearnedPersonalDelta()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t22");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "e1", ct);
        var v1Json = SerializeInputs(
            new BrainSynapseInputDto("pack-e1", "*", null, Echo, "e1", 0.55f, 0f, true, "training", "pack/math"));
        _ = await MergeKnowledgeAsync(client, brainId, "pack/math", v1Json, "PreferPersonalDelta", "merge", ct);

        var prop = await PropagateAsync(client, brainId, "training", "ch22", "finetune", ct: ct);
        var causeId = Assert.Single(prop.Impulses, static i => i.SignalType == "BrainReplySignal").CauseId;
        var learned = await LearnAsync(client, brainId, causeId, 1.0f, ct);
        var learnedDelta = Assert.Single(learned.Synapses, static s => s.Id == "pack-e1").PersonalDelta;
        Assert.True(learnedDelta > 0f);

        var v2Json = SerializeInputs(
            new BrainSynapseInputDto("pack-e1", "*", null, Echo, "e1", 0.65f, 0f, true, "training", "pack/math"));
        var upgraded = await MergeKnowledgeAsync(client, brainId, "pack/math", v2Json, "PreferPersonalDelta", "merge", ct);
        var syn = Assert.Single(upgraded.Synapses, static s => s.Id == "pack-e1");
        Assert.Equal(0.65f, syn.BaseWeight, 3);
        Assert.Equal(learnedDelta, syn.PersonalDelta, 3);
    }

    [Fact]
    public async Task T23_InhibitorySafetyWinsResolvesPolarityConflictSafely()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t23");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "unsafe", ct);
        _ = await ConnectSynapseAsync(client, brainId, "safe-edge", "*", null, Echo, "unsafe", mode: "plastic", baseWeight: 0.70f, isPlastic: true, knowledgeId: "safety/v1", ct: ct);

        var safetyUpdate = SerializeInputs(
            new BrainSynapseInputDto("safe-edge", "*", null, Echo, "unsafe", -0.92f, 0f, false, null, "safety/v1"));
        var merged = await MergeKnowledgeAsync(client, brainId, "safety/v1", safetyUpdate, "InhibitorySafetyWins", "merge", ct);

        Assert.True(merged.ConflictCount >= 1, $"Expected ConflictCount >= 1, got {merged.ConflictCount}");
        var syn = Assert.Single(merged.Synapses, static s => s.Id == "safe-edge");
        Assert.True(syn.EffectiveWeight < 0f, $"Expected inhibitory effective weight, got {syn.EffectiveWeight}");
    }

    [Fact]
    public async Task T24_ExtractDiffExportsOnlyLocallyAdaptedForkSynapses()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t24");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "adapted", ct);
        _ = await MountAsync(client, brainId, Echo, "untouched", ct);

        var packJson = SerializeInputs(
            new BrainSynapseInputDto("fork-adapted", "*", null, Echo, "adapted", 0.60f, 0f, true, "training", "fork/pack"),
            new BrainSynapseInputDto("fork-untouched", "*", null, Echo, "untouched", 0.05f, 0f, true, "training", "fork/pack"));
        _ = await MergeKnowledgeAsync(client, brainId, "fork/pack", packJson, "PreferPersonalDelta", "merge", ct);

        var prop = await PropagateAsync(client, brainId, "training", "ch24", "adapt", ct: ct);
        var causeId = Assert.Single(prop.Impulses, static i => i.SignalType == "BrainReplySignal").CauseId;
        _ = await LearnAsync(client, brainId, causeId, 1.0f, ct);

        var diff = await MergeKnowledgeAsync(client, brainId, "fork/pack", null, "PreferPersonalDelta", "extract_diff", ct);
        var exported = Assert.Single(diff.Synapses);
        Assert.Equal("fork-adapted", exported.Id);
        Assert.True(exported.PersonalDelta > 0f);
    }

    [Fact]
    public async Task T25_UninstallRemovesKnowledgePackWhileKeepingPersonalCircuits()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t25");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "personal", ct);
        _ = await MountAsync(client, brainId, Echo, "packnode", ct);
        _ = await ConnectSynapseAsync(client, brainId, "personal-edge", "*", null, Echo, "personal", mode: "pin", ct: ct);

        var packJson = SerializeInputs(
            new BrainSynapseInputDto("pack-edge", "*", null, Echo, "packnode", 0.70f, 0f, true, "training", "ephemeral/pack"));
        _ = await MergeKnowledgeAsync(client, brainId, "ephemeral/pack", packJson, "PreferPersonalDelta", "merge", ct);

        var uninstalled = await MergeKnowledgeAsync(client, brainId, "ephemeral/pack", null, "PreferPersonalDelta", "uninstall", ct);
        Assert.Equal(1, uninstalled.RemovedCount);
        Assert.DoesNotContain(uninstalled.Synapses, static s => s.Id == "pack-edge");
        Assert.Contains(uninstalled.Synapses, static s => s.Id == "personal-edge");
    }
}
