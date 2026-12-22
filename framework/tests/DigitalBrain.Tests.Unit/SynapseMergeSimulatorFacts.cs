using DigitalBrain.Engine;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Engine.Thinking;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class SynapseMergeSimulatorFacts
{
    private sealed record BenchmarkSignal(string Name) : Signal;
    private sealed record ResultSignal(string Label) : Signal;

    [Fact]
    public void SimulateRebasesKnowledgePreservingPersonalDeltaDetectsConflictsAndUnsatisfiedTargets()
    {
        var brainId = new BrainId("merge-brain");
        var (nA, nB, nMissing) = (new NeuronId(brainId, "node", "a"), new NeuronId(brainId, "node", "b"), new NeuronId(brainId, "node", "missing"));
        var current = new ISynapse[]
        {
            new WeightedSynapse(new SynapseId("s:rebase"), NeuronTarget.All, NeuronTarget.Of(nA), 0.5f, personalDelta: 0.1f, knowledge: new KnowledgeId("k:1")),
            new WeightedSynapse(new SynapseId("s:conflict"), NeuronTarget.All, NeuronTarget.Of(nB), 0.6f, personalDelta: 0.05f),
        };
        var incoming = new[]
        {
            new WeightedSynapse(new SynapseId("s:rebase"), NeuronTarget.All, NeuronTarget.Of(nA), 0.65f, personalDelta: 0f, knowledge: new KnowledgeId("k:2")),
            new WeightedSynapse(new SynapseId("s:conflict"), NeuronTarget.All, NeuronTarget.Of(nB), -0.7f, personalDelta: 0f),
            new WeightedSynapse(new SynapseId("s:missing"), NeuronTarget.All, NeuronTarget.Of(nMissing), 0.8f, personalDelta: 0f),
        };

        var report = SynapseMergeSimulator.Simulate(current, incoming, new HashSet<NeuronId> { nA, nB }, 0.25f, MergeResolutionPolicy.InhibitorySafetyWins);
        AssertMergeReport(report);
    }

    [Fact]
    public async Task ReplayAsyncDiffsCurrentAndCandidateBrainsDeterministically()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var current = TestBrainHost.Create("replay-cur");
        await using var candidate = TestBrainHost.Create("replay-cand");

        var idCur = new NeuronId(current.Brain.Id, "op", "1");
        var idCand = new NeuronId(candidate.Brain.Id, "op", "1");
        await current.Brain.MountAsync(new DelegateNeuron(idCur, static _ => [new ResultSignal("v1")]), ct);
        await candidate.Brain.MountAsync(new DelegateNeuron(idCand, static _ => [new ResultSignal("v2")]), ct);
        await current.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("r:1"), NeuronTarget.All, NeuronTarget.Of(idCur), 0.8f), ct);
        await candidate.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("r:1"), NeuronTarget.All, NeuronTarget.Of(idCand), 0.8f), ct);

        var diffs = await SynapseMergeSimulator.ReplayAsync(current.Brain, candidate.Brain, [new BenchmarkSignal("q1")], ct);
        Assert.False(Assert.Single(diffs).OutputsMatch);
    }

    private static void AssertMergeReport(SynapseMergeReport report)
    {
        var missing = Assert.Single(report.UnsatisfiedTargets);
        Assert.Equal(new SynapseId("s:missing"), missing.Id);

        var rebased = Assert.Single(report.Rebased);
        Assert.Equal(0.65f, rebased.BaseWeight, precision: 4);
        Assert.Equal(0.1f, rebased.PersonalDelta, precision: 4);
        Assert.Equal(new KnowledgeId("k:2"), rebased.Knowledge);

        var conflict = Assert.Single(report.Conflicts);
        Assert.True(conflict.OppositePolarity);
        var resolved = report.MergedSynapses.Single(static s => s.Id == new SynapseId("s:conflict"));
        Assert.True(resolved.EffectiveWeight < 0f);
    }
}
