using DigitalBrain.Decisions;
using DigitalBrain.Specifications;
using DigitalBrain.Testing;
using DigitalBrain.Vectors;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed record SemanticProbeSignal(EmbeddingVector Meaning) : Signal, ISemanticSignal;

public sealed class ProcrustesAndDecisionHeadFacts
{
    [Fact]
    public void ProcrustesGaugeAlignsRotatedEncoderSpaceOntoCanonicalSpace()
    {
        const int dim = 16;
        var gauge = new ProcrustesGauge384(dim);
        var refs = CreateOrthogonalBasisAnchors(dim);
        var rotated = refs.Select(v => RotatePairs(v, 0.73f)).ToArray();

        gauge.CalibrateEncoder("encoder-rotated", rotated, refs);
        Assert.True(gauge.IsCalibrated("encoder-rotated"));

        var testVec = new float[dim];
        testVec[0] = 0.6f;
        testVec[1] = 0.8f;
        var expected = gauge.ProjectToEmbedding(null, testVec);
        var aligned = gauge.ProjectToEmbedding("encoder-rotated", RotatePairs(testVec, 0.73f));

        Assert.Equal(VectorSpaceId.Canonical384, aligned.Space);
        Assert.True(expected.CosineSimilarityTo(aligned) > 0.98f);
    }

    [Fact]
    public async Task DecisionHeadSynapseRoutesConfidentStimulusAndAbstainsOnWideInterval()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("decision-brain");
        var targetId = new NeuronId(host.Brain.Id, new NeuronType("act"), new NeuronKey("approve"));
        var target = new DelegateNeuron(targetId, _ => [new PongSignal("approved")]);
        await host.Brain.MountAsync(target, ct);

        var confidentHead = new CalibratedDecisionHead(
            "head-confident", VectorSpaceId.Canonical384, 2, ["approve", "reject"], [4f, 0f, 0f, 4f], [0f, 0f],
            abstentionThreshold: 0.7f, maxIntervalWidth: 0.25f, calibrationMargin: 0.05f);
        var uncertainHead = new CalibratedDecisionHead(
            "head-uncertain", VectorSpaceId.Canonical384, 2, ["approve", "reject"], [4f, 0f, 0f, 4f], [0f, 0f],
            abstentionThreshold: 0.7f, maxIntervalWidth: 0.15f, calibrationMargin: 0.20f);

        await host.Brain.ConnectAsync(new DecisionHeadSynapse(
            new SynapseId("dh-1"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(targetId),
            SignalSpecifications.Any(), confidentHead, requiredAction: "approve"), ct);

        var vec = new EmbeddingVector(VectorSpaceId.Canonical384, new float[] { 1f, 0f });
        var wave = await host.StimulateAndRecordAsync(new SemanticProbeSignal(vec), ct: ct);
        _ = WaveAssertions.AssertFired<PongSignal>(wave);

        var uncertainEval = uncertainHead.Evaluate(vec);
        Assert.True(uncertainEval.Abstained);
        Assert.True(uncertainEval.Interval.Width > uncertainHead.MaxIntervalWidth);
    }

    private static float[][] CreateOrthogonalBasisAnchors(int dim)
    {
        var anchors = new float[dim][];
        for (var i = 0; i < dim; i++)
        {
            var vec = new float[dim];
            vec[i] = 1f;
            anchors[i] = vec;
        }

        return anchors;
    }

    private static float[] RotatePairs(float[] input, float angle)
    {
        var c = MathF.Cos(angle);
        var s = MathF.Sin(angle);
        var output = new float[input.Length];
        for (var i = 0; i < input.Length; i += 2)
        {
            output[i] = (c * input[i]) - (s * input[i + 1]);
            output[i + 1] = (s * input[i]) + (c * input[i + 1]);
        }

        return output;
    }
}
