using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DigitalBrain.Engine;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class KnowledgeMergerFacts
{
    private sealed record VectorInputSignal(float[] Values) : Signal, ICanonicalSignal
    {
        public void WriteCanonical(IncrementalHash hasher)
            => hasher.AppendData(MemoryMarshal.AsBytes(Values.AsSpan()));
    }

    private sealed record VectorOutputSignal(float[] Values) : Signal, ICanonicalSignal
    {
        public void WriteCanonical(IncrementalHash hasher)
            => hasher.AppendData(MemoryMarshal.AsBytes(Values.AsSpan()));
    }

    [Fact]
    public void KnowledgeMergerRebasesKnowledgeIdPreservesPersonalDeltaDetectsConflictsAndReportsUnsatisfied()
    {
        var (current, incoming, mounted) = BuildMergeScenario();
        var report = KnowledgeMerger.Merge(current, incoming, mounted, conflictThreshold: 0.25f, MergeResolutionPolicy.InhibitorySafetyWins);

        var rebased = Assert.Single(report.Rebased);
        Assert.Equal(new KnowledgeId("k:v2"), rebased.Knowledge);
        Assert.Equal(0.55f, rebased.BaseWeight, 4);
        Assert.Equal(0.12f, rebased.PersonalDelta, 4);

        var conflict = Assert.Single(report.Conflicts);
        Assert.True(conflict.OppositePolarity);
        var resolvedGuard = report.MergedSynapses.Single(static s => s.Id == new SynapseId("s:guard"));
        Assert.Equal(-0.60f, resolvedGuard.EffectiveWeight, 4);

        var unsatisfied = Assert.Single(report.UnsatisfiedTargets);
        Assert.Equal(new SynapseId("s:missing"), unsatisfied.Id);
    }

    [Fact]
    public void KnowledgeMergerExtractDiffAndSelectForRemovalFilterDeterministically()
    {
        var brain = new BrainId("diff-brain");
        var src = new NeuronId(brain, "sensor", "in");
        var dst = new NeuronId(brain, "motor", "out");
        var kA = new KnowledgeId("pack:a");
        var kB = new KnowledgeId("pack:b");

        IReadOnlyList<ISynapse> synapses =
        [
            new WeightedSynapse(new SynapseId("s:unchanged"), src, dst, 0.50f, 0f, isPlastic: true, knowledge: kA),
            new WeightedSynapse(new SynapseId("s:learned-a"), src, dst, 0.50f, 0.15f, isPlastic: true, knowledge: kA),
            new WeightedSynapse(new SynapseId("stdp:shortcut"), src, dst, 0.40f, 0f, isPlastic: true, knowledge: kA),
            new WeightedSynapse(new SynapseId("s:learned-b"), src, dst, 0.60f, -0.20f, isPlastic: true, knowledge: kB),
        ];

        var allDiff = KnowledgeMerger.ExtractDiff(synapses);
        Assert.Equal(["s:learned-a", "s:learned-b", "stdp:shortcut"], [.. allDiff.Select(static s => s.Id.Value)]);

        var packADiff = KnowledgeMerger.ExtractDiff(synapses, kA);
        Assert.Equal(["s:learned-a", "stdp:shortcut"], [.. packADiff.Select(static s => s.Id.Value)]);

        var packARemoval = KnowledgeMerger.SelectForRemoval(synapses, kA);
        Assert.Equal(["s:learned-a", "s:unchanged", "stdp:shortcut"], [.. packARemoval.Select(static id => id.Value)]);
    }

    [Fact]
    public async Task BrainReplayTesterDiffsCurrentAndCandidateBrainsIncludingCanonicalArraySignals()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var current = TestBrainHost.Create("replay-current");
        await using var candidate = TestBrainHost.Create("replay-candidate");
        await using var drifted = TestBrainHost.Create("replay-drifted");
        await MountScalerAsync(current.Brain, scale: 2f, ct);
        await MountScalerAsync(candidate.Brain, scale: 2f, ct);
        await MountScalerAsync(drifted.Brain, scale: 3f, ct);

        Signal[] benchmarks = [new VectorInputSignal([1f, 2f, 3f]), new VectorInputSignal([4f, 5f, 6f])];
        var matching = await BrainReplayTester.ReplayAsync(current.Brain, candidate.Brain, benchmarks, ct);
        Assert.All(matching, static d => Assert.True(d.OutputsMatch));

        var mismatched = await BrainReplayTester.ReplayAsync(current.Brain, drifted.Brain, benchmarks, ct);
        Assert.All(mismatched, static d => Assert.False(d.OutputsMatch));
    }

    private static (IReadOnlyList<ISynapse> Current, IReadOnlyList<WeightedSynapse> Incoming, HashSet<NeuronId> Mounted) BuildMergeScenario()
    {
        var brain = new BrainId("merge-brain");
        var src = new NeuronId(brain, "sensor", "in");
        var safeDst = new NeuronId(brain, "motor", "safe");
        var guardDst = new NeuronId(brain, "motor", "guard");
        var missingDst = new NeuronId(brain, "motor", "missing");

        IReadOnlyList<ISynapse> current =
        [
            new WeightedSynapse(new SynapseId("s:rebase"), src, safeDst, 0.50f, 0.12f, isPlastic: true, knowledge: new KnowledgeId("k:v1")),
            new WeightedSynapse(new SynapseId("s:guard"), src, guardDst, -0.60f, 0f, isPlastic: true, knowledge: new KnowledgeId("k:v1")),
        ];
        IReadOnlyList<WeightedSynapse> incoming =
        [
            new WeightedSynapse(new SynapseId("s:rebase"), src, safeDst, 0.55f, 0f, isPlastic: true, knowledge: new KnowledgeId("k:v2")),
            new WeightedSynapse(new SynapseId("s:guard"), src, guardDst, 0.70f, 0f, isPlastic: true, knowledge: new KnowledgeId("k:v2")),
            new WeightedSynapse(new SynapseId("s:missing"), src, missingDst, 0.80f, 0f, isPlastic: true, knowledge: new KnowledgeId("k:v2")),
        ];
        return (current, incoming, [src, safeDst, guardDst]);
    }

    private static async ValueTask MountScalerAsync(Brain brain, float scale, CancellationToken ct)
    {
        var neuron = new DelegateNeuron(
            new NeuronId(brain.Id, "op", "scale"),
            s => s is VectorInputSignal v ? [new VectorOutputSignal(v.Values.Select(x => x * scale).ToArray())] : []);
        await brain.MountAsync(neuron, ct);
        await brain.ConnectAsync(WeightedSynapse.For<VectorInputSignal>(new SynapseId("in:scale"), NeuronTarget.All, neuron.Id, 0.9f), ct);
    }
}
