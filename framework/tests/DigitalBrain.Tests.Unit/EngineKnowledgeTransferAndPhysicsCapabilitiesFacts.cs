using DigitalBrain.Engine;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class EngineKnowledgeTransferAndPhysicsCapabilitiesFacts
{
    private sealed record MorphogenQuery(string Species) : Signal;
    private sealed record StiffSignal(string Species) : Signal;
    private sealed record SolverResult(string Solver) : Signal;

    private sealed record EvidencePulse(bool IncludeAllThree, bool WeakGuard, bool StrongGuard) : Signal;
    private sealed record CueSignal(string Channel) : Signal;
    private sealed record GuardSignal(string Strength) : Signal;
    private sealed record OperatorFired(string Status) : Signal;

    [Fact]
    public async Task CrossDisciplinaryKnowledgeTransferInhibitorySafetyDiffAndUninstall()
    {
        var ct = TestContext.Current.CancellationToken;
        var elenaPack = new KnowledgeId("elena/imex-pde");
        var naivePack = new KnowledgeId("naive/ode-pack");
        var bioPack = new KnowledgeId("marco/bio");

        await using var elena = TestBrainHost.Create("elena-math", new BrainOptions { Learning = new LearningOptions { Rate = 0.25f } });
        var elenaDiff = await BuildAndExtractElenaDiffAsync(elena.Brain, elenaPack, ct);
        Assert.Equal(2, elenaDiff.Count);

        await using var marco = TestBrainHost.Create("marco-bio");
        var (bioAnchor, rk4, imex) = await WireMarcoBiologyBrainAsync(marco.Brain, bioPack, ct);
        var naiveConflict = WeightedSynapse.Plastic<StiffSignal>(
            new SynapseId("elena:stiff-rk4"), bioAnchor.Id, rk4.Id, 0.85f, knowledge: naivePack);

        _ = await ApplyMergeAsync(marco.Brain, elenaDiff, ct);
        var conflictReport = await ApplyMergeAsync(marco.Brain, [naiveConflict], ct);
        var conflict = Assert.Single(conflictReport.Conflicts);
        Assert.True(conflict.OppositePolarity);

        var solved = await marco.Brain.AskAsync<SolverResult>(new MorphogenQuery("turing-stripe"), ct);
        Assert.Equal("imex", solved.Signal.Solver);
        rk4.AssertNotActivated();
        Assert.Equal(1, imex.ActivationCount);

        await VerifyLocalFineTuneAndCleanUninstallAsync(marco.Brain, solved.Cause, elenaPack, ct);
    }

    [Fact]
    public async Task MultiEvidenceCoincidenceGatingAndConductedInhibitionPhysics()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId("coincidence-physics");
        var opId = new NeuronId(brainId, "op", "gate");
        var options = new BrainOptions { DefaultThreshold = 0.25f }.WithNeuronThreshold(opId, 0.70f);
        await using var host = TestBrainHost.Create(brainId.Value, options);
        var op = await WireCoincidenceAndGuardBrainAsync(host.Brain, opId, ct);

        _ = await host.PropagateAndRecordAsync(new EvidencePulse(IncludeAllThree: false, WeakGuard: false, StrongGuard: false), ct);
        op.AssertNotActivated();

        var converged = await host.Brain.AskAsync<OperatorFired>(new EvidencePulse(IncludeAllThree: true, WeakGuard: false, StrongGuard: false), ct);
        Assert.Equal("fired", converged.Signal.Status);
        Assert.Equal(1, op.ActivationCount);

        var softSub = await host.Brain.AskAsync<OperatorFired>(new EvidencePulse(IncludeAllThree: true, WeakGuard: true, StrongGuard: false), ct);
        Assert.Equal("fired", softSub.Signal.Status);
        Assert.Equal(2, op.ActivationCount);

        _ = await host.PropagateAndRecordAsync(new EvidencePulse(IncludeAllThree: true, WeakGuard: false, StrongGuard: true), ct);
        Assert.Equal(2, op.ActivationCount);
    }

    private static async ValueTask<IReadOnlyList<WeightedSynapse>> BuildAndExtractElenaDiffAsync(
        Brain brain,
        KnowledgeId pack,
        CancellationToken ct)
    {
        var stiff = new DelegateNeuron(new NeuronId(brain.Id, "anchor", "stiff"), static s => s is MorphogenQuery q ? [new StiffSignal(q.Species)] : []);
        var rk4 = new DelegateNeuron(new NeuronId(brain.Id, "solver", "rk4"), static _ => [new SolverResult("rk4")]);
        var imex = new DelegateNeuron(new NeuronId(brain.Id, "solver", "imex"), static _ => [new SolverResult("imex")]);
        await MountAllAsync(brain, [stiff, rk4, imex], ct);

        await brain.ConnectAsync(WeightedSynapse.Pin<MorphogenQuery>(new SynapseId("elena:in"), NeuronTarget.All, stiff.Id), ct);
        await brain.ConnectAsync(WeightedSynapse.Plastic<StiffSignal>(new SynapseId("elena:stiff-rk4"), stiff.Id, rk4.Id, -0.30f, personalDelta: -0.25f, knowledge: pack), ct);
        await brain.ConnectAsync(WeightedSynapse.Plastic<StiffSignal>(new SynapseId("elena:stiff-imex"), stiff.Id, imex.Id, 0.55f, personalDelta: 0.20f, knowledge: pack), ct);
        return KnowledgeMerger.ExtractDiff(await brain.GetSynapsesAsync(ct), pack);
    }

    private static async ValueTask<(DelegateNeuron Anchor, DelegateNeuron Rk4, DelegateNeuron Imex)> WireMarcoBiologyBrainAsync(
        Brain brain,
        KnowledgeId bioPack,
        CancellationToken ct)
    {
        var anchor = new DelegateNeuron(new NeuronId(brain.Id, "anchor", "stiff"), static s => s is MorphogenQuery q ? [new StiffSignal(q.Species)] : []);
        var rk4 = new DelegateNeuron(new NeuronId(brain.Id, "solver", "rk4"), static _ => [new SolverResult("rk4")]);
        var imex = new DelegateNeuron(new NeuronId(brain.Id, "solver", "imex"), static _ => [new SolverResult("imex")]);
        await MountAllAsync(brain, [anchor, rk4, imex], ct);

        await brain.ConnectAsync(WeightedSynapse.Pin<MorphogenQuery>(new SynapseId("bio:morphogen"), NeuronTarget.All, anchor.Id, bioPack), ct);
        await brain.ConnectAsync(WeightedSynapse.Pin<StiffSignal>(new SynapseId("bio:default-rk4"), anchor.Id, rk4.Id, bioPack), ct);
        return (anchor, rk4, imex);
    }

    private static async ValueTask<KnowledgeMergeReport> ApplyMergeAsync(
        Brain brain,
        IReadOnlyList<WeightedSynapse> incoming,
        CancellationToken ct)
    {
        var current = await brain.GetSynapsesAsync(ct);
        var report = KnowledgeMerger.Merge(current, incoming, brain.GetMountedNeurons(), 0.25f, MergeResolutionPolicy.InhibitorySafetyWins);
        foreach (var synapse in report.MergedSynapses) { await brain.ConnectAsync(synapse, ct); }
        return report;
    }

    private static async ValueTask VerifyLocalFineTuneAndCleanUninstallAsync(
        Brain brain,
        CauseId cause,
        KnowledgeId elenaPack,
        CancellationToken ct)
    {
        var before = (await brain.GetSynapsesAsync(ct)).OfType<WeightedSynapse>().Single(static s => s.Id == new SynapseId("elena:stiff-imex"));
        await brain.LearnAsync(cause, Outcome.Success, ct);
        var after = (await brain.GetSynapsesAsync(ct)).OfType<WeightedSynapse>().Single(static s => s.Id == new SynapseId("elena:stiff-imex"));

        Assert.Equal(before.BaseWeight, after.BaseWeight);
        Assert.True(after.PersonalDelta > before.PersonalDelta);

        var toRemove = KnowledgeMerger.SelectForRemoval(await brain.GetSynapsesAsync(ct), elenaPack);
        Assert.Equal(2, toRemove.Count);
        foreach (var id in toRemove) { await brain.DisconnectAsync(id, ct); }

        var remaining = await brain.GetSynapsesAsync(ct);
        Assert.Contains(remaining, static s => s.Id == new SynapseId("bio:morphogen"));
        Assert.DoesNotContain(remaining, static s => s.Id == new SynapseId("elena:stiff-imex"));
    }

    private static async ValueTask<DelegateNeuron> WireCoincidenceAndGuardBrainAsync(Brain brain, NeuronId opId, CancellationToken ct)
    {
        var c1 = new DelegateNeuron(new NeuronId(brain.Id, "cue", "1"), static _ => [new CueSignal("sensory")]);
        var c2 = new DelegateNeuron(new NeuronId(brain.Id, "cue", "2"), static s => s is EvidencePulse { IncludeAllThree: true } ? [new CueSignal("hyp")] : []);
        var c3 = new DelegateNeuron(new NeuronId(brain.Id, "cue", "3"), static s => s is EvidencePulse { IncludeAllThree: true } ? [new CueSignal("ctx")] : []);
        var weak = new DelegateNeuron(new NeuronId(brain.Id, "guard", "weak"), static s => s is EvidencePulse { WeakGuard: true } ? [new GuardSignal("weak")] : []);
        var strong = new DelegateNeuron(new NeuronId(brain.Id, "guard", "strong"), static s => s is EvidencePulse { StrongGuard: true } ? [new GuardSignal("strong")] : []);
        var op = new DelegateNeuron(opId, static _ => [new OperatorFired("fired")]);
        await MountAllAsync(brain, [c1, c2, c3, weak, strong, op], ct);

        await brain.ConnectAsync(WeightedSynapse.Pin<EvidencePulse>(new SynapseId("in:c1"), NeuronTarget.All, c1.Id), ct);
        await brain.ConnectAsync(WeightedSynapse.Pin<EvidencePulse>(new SynapseId("in:c2"), NeuronTarget.All, c2.Id), ct);
        await brain.ConnectAsync(WeightedSynapse.Pin<EvidencePulse>(new SynapseId("in:c3"), NeuronTarget.All, c3.Id), ct);
        await brain.ConnectAsync(WeightedSynapse.Plastic<EvidencePulse>(new SynapseId("in:weak"), NeuronTarget.All, weak.Id, 0.26f), ct);
        await brain.ConnectAsync(WeightedSynapse.Pin<EvidencePulse>(new SynapseId("in:strong"), NeuronTarget.All, strong.Id), ct);

        await brain.ConnectAsync(WeightedSynapse.Plastic<CueSignal>(new SynapseId("op:c1"), c1.Id, op.Id, 0.45f), ct);
        await brain.ConnectAsync(WeightedSynapse.Plastic<CueSignal>(new SynapseId("op:c2"), c2.Id, op.Id, 0.45f), ct);
        await brain.ConnectAsync(WeightedSynapse.Plastic<CueSignal>(new SynapseId("op:c3"), c3.Id, op.Id, 0.45f), ct);
        await brain.ConnectAsync(WeightedSynapse.Inhibit<GuardSignal>(new SynapseId("op:weak"), weak.Id, op.Id, -0.40f), ct);
        await brain.ConnectAsync(WeightedSynapse.Inhibit<GuardSignal>(new SynapseId("op:strong"), strong.Id, op.Id, -0.40f), ct);
        return op;
    }

    private static async ValueTask MountAllAsync(Brain brain, INeuron[] neurons, CancellationToken ct)
    {
        for (var i = 0; i < neurons.Length; i++) { await brain.MountAsync(neurons[i], ct); }
    }
}
