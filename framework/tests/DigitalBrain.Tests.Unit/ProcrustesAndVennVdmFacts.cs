using DigitalBrain.Engine;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Engine.Thinking;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class ProcrustesAndVennVdmFacts
{
    private sealed record VectorProbeSignal(ReadOnlyMemory<float> Vector384) : Signal, IVectorSignal;
    private sealed record RoutedSignal(string Branch) : Signal;

    [Fact]
    public void Procrustes384RecoversOrthogonalSubspaceAndFailsClosedOnUncalibratedEncoder()
    {
        var procrustes = new Procrustes384();
        Assert.False(procrustes.IsCalibrated("missing-enc"));
        _ = Assert.Throws<InvalidOperationException>(() => procrustes.Project("missing-enc", new float[Procrustes384.CanonicalDimensions]));

        var dim = Procrustes384.CanonicalDimensions;
        var basis = ProcrustesLandmarks.ReferenceBasis384;
        var landmarks = new List<float[]>(ProcrustesLandmarks.LandmarkCount);
        for (var k = 0; k < ProcrustesLandmarks.LandmarkCount; k++)
        {
            var src = new float[dim];
            var rowOff = k * dim;
            for (var d = 0; d < dim; d++)
            {
                src[(d + 7) % dim] = basis[rowOff + d];
            }

            landmarks.Add(src);
        }

        procrustes.CalibrateEncoder("shifted-enc", landmarks);
        Assert.True(procrustes.IsCalibrated("shifted-enc"));

        var projected = procrustes.Project("shifted-enc", landmarks[0]);
        var cosine = VectorMath.Dot(projected, basis.AsSpan(0, dim));
        Assert.True(cosine > 0.99f, $"Expected alignment cosine > 0.99, got {cosine}.");
    }

    [Theory]
    [InlineData(VennHeadKind.CosineAbstention)]
    [InlineData(VennHeadKind.LinearChoice)]
    [InlineData(VennHeadKind.Rank16BilinearAwr)]
    public void VennVdmCompilesCalibratedHeadRoutesInDistributionAndAbstainsOnOod(VennHeadKind kind)
    {
        var brainId = new BrainId("venn-unit");
        var (tA, tB) = (NeuronTarget.Of(new NeuronId(brainId, "branch", "a")), NeuronTarget.Of(new NeuronId(brainId, "branch", "b")));
        var synapse = VennVdmBrainEngine.CompileHead(
            new SynapseId($"venn:{kind}"),
            NeuronTarget.All,
            kind,
            BuildTwoClusterCases(tA, tB, countPerCluster: 50),
            abstentionThreshold: 0.75f,
            maxEpochs: 80);

        Assert.True(synapse.IsCalibrated, $"Expected calibrated head for {kind}, ReportEce={synapse.ReportEce}.");
        Assert.True(synapse.ReportEce <= 0.08, $"Expected ReportEce <= 0.08, got {synapse.ReportEce}.");

        var decisionA = synapse.Evaluate(CreateBasisVector(0));
        var decisionB = synapse.Evaluate(CreateBasisVector(1));
        Assert.False(decisionA.Abstained);
        Assert.Equal(tA, decisionA.BestTarget);
        Assert.False(decisionB.Abstained);
        Assert.Equal(tB, decisionB.BestTarget);
        Assert.True(synapse.Evaluate(new float[VennSynapse.Dimensions]).Abstained, $"Expected abstention on OOD vector for {kind}.");
    }

    [Fact]
    public async Task CompositeBrainEngineComposesVennVdmAndResonanceEngines()
    {
        var ct = TestContext.Current.CancellationToken;
        var vennEngine = new VennVdmBrainEngine();
        var resonanceEngine = new ResonanceBrainEngine();
        var composite = new CompositeBrainEngine([vennEngine, resonanceEngine]);
        await using var host = TestBrainHost.Create("composite-brain", engine: composite);

        var vennNeuron = new DelegateNeuron(new NeuronId(host.Brain.Id, "route", "venn"), static _ => [new RoutedSignal("venn")]);
        var resNeuron = new DelegateNeuron(new NeuronId(host.Brain.Id, "route", "res"), static _ => [new RoutedSignal("res")]);
        await host.Brain.MountAsync(vennNeuron, ct);
        await host.Brain.MountAsync(resNeuron, ct);

        var cases = BuildTwoClusterCases(NeuronTarget.Of(vennNeuron.Id), NeuronTarget.Of(resNeuron.Id), countPerCluster: 15);
        var vennSynapse = VennVdmBrainEngine.CompileHead(
            new SynapseId("comp:venn"),
            NeuronTarget.All,
            VennHeadKind.CosineAbstention,
            cases,
            abstentionThreshold: 0.5f);
        await host.Brain.ConnectAsync(vennSynapse, ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("comp:res"), NeuronTarget.All, NeuronTarget.Of(resNeuron.Id), 0.8f, signalType: SignalTypes.Of<VectorProbeSignal>()), ct);

        var wave = await host.PropagateAndRecordAsync(new VectorProbeSignal(CreateBasisVector(0)), ct);
        var branches = wave.Where(static i => i.Source is not null).Select(static i => ((RoutedSignal)i.Signal).Branch).OrderBy(static b => b, StringComparer.Ordinal).ToArray();
        Assert.Equal(["res", "venn"], branches);
    }

    private static VennTrainingCase[] BuildTwoClusterCases(NeuronTarget a, NeuronTarget b, int countPerCluster)
    {
        var cases = new List<VennTrainingCase>(countPerCluster * 2);
        for (var i = 0; i < countPerCluster; i++)
        {
            cases.Add(new VennTrainingCase(a, CreateClusterVector(0, 10 + i, 0.04f), 1f));
            cases.Add(new VennTrainingCase(b, CreateClusterVector(1, 50 + i, 0.04f), 1f));
        }

        return [.. cases];
    }

    private static float[] CreateBasisVector(int index)
    {
        var v = new float[VennSynapse.Dimensions];
        v[index] = 1f;
        return v;
    }

    private static float[] CreateClusterVector(int primaryIndex, int noiseIndex, float noise)
    {
        var v = new float[VennSynapse.Dimensions];
        v[primaryIndex] = 1f;
        v[noiseIndex % VennSynapse.Dimensions] = noise;
        VectorMath.NormalizeInPlace(v);
        return v;
    }
}
