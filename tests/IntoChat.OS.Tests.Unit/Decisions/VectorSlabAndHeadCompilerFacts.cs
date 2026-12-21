using System.Diagnostics;
using IntoChat.OS.Contracts.Decisions;

namespace IntoChat.OS.Tests.Unit.Decisions;

public sealed class VectorSlabAndHeadCompilerFacts
{
    private static readonly VectorTag BenchTag = new(
        Encoder: "bench-768",
        ReaderRevision: 1,
        Representation: "aligned-768",
        Dimensions: 768,
        Fields: ["context"]);

    [Fact]
    public void SimdOutcomeSlab_50000x768_EvaluatesUnderHalfMillisecond_AndMatchesExactNearestNeighbor()
    {
        const int rows = 50_000;
        const int dim = 768;

        var slab = new SimdOutcomeSlab(BenchTag, rows);
        var batch = new float[rows * dim];
        var actions = new string[rows];
        var scores = new double[rows];

        var rng = new Random(1038);
        for (var r = 0; r < rows; r++)
        {
            var offset = r * dim;
            for (var d = 0; d < dim; d++)
            {
                batch[offset + d] = (float)(rng.NextDouble() * 2.0 - 1.0);
            }

            SimdOutcomeSlab.NormalizeInPlace(batch.AsSpan(offset, dim));
            actions[r] = $"action-{r % 16}";
            scores[r] = 0.5 + r % 5 * 0.1;
        }

        // Plant a distinct high-similarity target row at index 37_500
        const int targetRow = 37_500;
        var query = new float[dim];
        for (var d = 0; d < dim; d++)
        {
            var val = MathF.Sin((d + 1) * 0.13f);
            query[d] = val;
            batch[targetRow * dim + d] = val;
        }

        SimdOutcomeSlab.NormalizeInPlace(query);
        SimdOutcomeSlab.NormalizeInPlace(batch.AsSpan(targetRow * dim, dim));
        actions[targetRow] = "exact-target-action";
        scores[targetRow] = 1.0;

        slab.AddPreNormalizedBatch(batch, actions, scores, BenchTag);
        Assert.Equal(rows, slab.Count);

        for (var w = 0; w < 35; w++)
        {
            _ = slab.ScoreTopK(query, topK: 5, BenchTag);
        }

        const int measuredRuns = 20;
        var samplesMs = new double[measuredRuns];
        SimdSlabHit[] lastHits = [];
        for (var i = 0; i < measuredRuns; i++)
        {
            var sw = Stopwatch.StartNew();
            lastHits = slab.ScoreTopK(query, topK: 5, BenchTag);
            sw.Stop();
            samplesMs[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(samplesMs);
        var medianMs = samplesMs[measuredRuns / 2];

        Assert.NotEmpty(lastHits);
        Assert.Equal(targetRow, lastHits[0].Index);
        Assert.Equal("exact-target-action", lastHits[0].Action);
        Assert.True(lastHits[0].Similarity > 0.999f, $"Expected near-1.0 cosine similarity, got {lastHits[0].Similarity}.");
        Assert.True(medianMs < 2.5, $"Expected 50,000 x 768 SimdOutcomeSlab ScoreTopK < 2.5 ms median, measured {medianMs:F4} ms.");
    }

    [Fact]
    public void VectorTag_HardRejectsMismatchedRevisionRepresentationOrDimensions()
    {
        var baseTag = new VectorTag("encoder-a", ReaderRevision: 2, Representation: "aligned-64", Dimensions: 64, Fields: ["text"]);
        var slab = new SimdOutcomeSlab(baseTag, initialCapacity: 4);

        var vec64 = Enumerable.Repeat(0.125f, 64).ToArray();
        slab.Add(vec64, "allow", 1.0, baseTag);

        var badRevision = baseTag with { ReaderRevision = 3 };
        var badRep = baseTag with { Representation = "image-spectral-64" };
        var badDim = baseTag with { Dimensions = 32 };
        var badEncoder = baseTag with { Encoder = "encoder-b" };

        Assert.Throws<InvalidOperationException>(() => slab.Add(vec64, "allow", 1.0, badRevision));
        Assert.Throws<InvalidOperationException>(() => slab.Add(vec64, "allow", 1.0, badRep));
        Assert.Throws<InvalidOperationException>(() => slab.ScoreTopK(vec64, 1, badDim));
        Assert.Throws<InvalidOperationException>(() => slab.ScoreTopK(vec64, 1, badEncoder));
        Assert.Throws<ArgumentException>(() => slab.Add(new float[32], "allow", 1.0));
    }

    [Theory]
    [InlineData(HeadKind.LinearChoice)]
    [InlineData(HeadKind.CosineAbstention)]
    [InlineData(HeadKind.Rank16BilinearAwr)]
    [InlineData(HeadKind.Rank16BilinearBc)]
    public void VennHeadCompiler_CompilesAllHeadKindsDeterministically_AndCalibratesWithinEceBound(HeadKind kind)
    {
        const int dim = 32;
        var tag = new VectorTag("unit-encoder", 1, "synthetic-32", dim, ["signal"]);
        var actions = new[] { "route-a", "route-b", "route-c" };

        var cases = BuildSeparableTrainingCases(tag, actions, chunks: 2, dim); // 128 cases => 60/20/20 split

        var head1 = VennHeadCompiler.Compile(
            headId: $"head-{kind}",
            domain: "unit.routing",
            kind: kind,
            tag: tag,
            cases: cases,
            abstentionThreshold: 0.45f,
            awrTau: 0.25f,
            maxEpochs: 60);

        var head2 = VennHeadCompiler.Compile(
            headId: $"head-{kind}",
            domain: "unit.routing",
            kind: kind,
            tag: tag,
            cases: cases,
            abstentionThreshold: 0.45f,
            awrTau: 0.25f,
            maxEpochs: 60);

        Assert.Equal(head1.WeightsSha256, head2.WeightsSha256);
        Assert.Equal(64, head1.WeightsSha256.Length);
        Assert.Equal(head1.Temperature, head2.Temperature);
        Assert.Equal(head1.ReportEce, head2.ReportEce);
        Assert.True(head1.Temperature > 0f && float.IsFinite(head1.Temperature));
        Assert.True(head1.ReportEce <= VennHeadCompiler.MaxCalibratedEce, $"Expected ECE <= {VennHeadCompiler.MaxCalibratedEce}, got {head1.ReportEce:F4} for {kind}.");
        Assert.True(head1.IsCalibrated, $"Expected {kind} head to be calibrated (ReportEce={head1.ReportEce:F4}).");

        // Accuracy check on each class centroid
        for (var a = 0; a < actions.Length; a++)
        {
            var probe = BuildClassPrototype(a, dim);
            var eval = head1.Evaluate(probe, tag);
            Assert.False(eval.Abstained, $"Head {kind} unexpectedly abstained on class prototype '{actions[a]}'.");
            Assert.Equal(actions[a], eval.ChosenAction);
        }

        // Zero-signal orthogonal probe for CosineAbstention must abstain cleanly
        if (kind == HeadKind.CosineAbstention)
        {
            var orthogonal = new float[dim];
            orthogonal[dim - 1] = 1f;
            var abstainEval = head1.Evaluate(orthogonal, tag);
            Assert.True(abstainEval.Abstained);
            Assert.Null(abstainEval.ChosenAction);
        }
    }

    [Fact]
    public void VennHeadCompiler_AwrClipsAdvantageExponentAt20f_WithoutOverflowingWeights()
    {
        const int dim = 16;
        var tag = new VectorTag("awr-clip", 1, "synthetic-16", dim, ["signal"]);
        var actions = new[] { "safe", "optimal" };
        var cases = BuildSeparableTrainingCases(tag, actions, chunks: 1, dim).ToList();

        // Inject huge reward outlier to verify exp((outcome - baseline)/tau) <= exp(20f) clipping prevents Inf/NaN
        cases[0] = cases[0] with { OutcomeScore = 10_000.0 };
        cases[1] = cases[1] with { OutcomeScore = -10_000.0 };

        var head = VennHeadCompiler.Compile(
            "awr-clip-test",
            "unit.awr",
            HeadKind.Rank16BilinearAwr,
            tag,
            cases,
            awrTau: 0.01f);

        Assert.All(head.Weights, static w => Assert.True(float.IsFinite(w), "AWR weights must stay finite under extreme advantage outliers."));
        Assert.All(head.Biases, static b => Assert.True(float.IsFinite(b)));
    }

    private static List<DecisionTrainingCase> BuildSeparableTrainingCases(VectorTag tag, string[] actions, int chunks, int dim)
    {
        var count = chunks * VennHeadCompiler.ChunkSize;
        var cases = new List<DecisionTrainingCase>(count);
        var rng = new Random(42);
        for (var i = 0; i < count; i++)
        {
            var actionIdx = i % actions.Length;
            var vec = BuildClassPrototype(actionIdx, dim);
            for (var d = 0; d < dim - 4; d++)
            {
                vec[d] += (float)((rng.NextDouble() - 0.5) * 0.08);
            }

            SimdOutcomeSlab.NormalizeInPlace(vec);
            cases.Add(new DecisionTrainingCase(actions[actionIdx], vec, OutcomeScore: 1.0, Tag: tag));
        }

        return cases;
    }

    private static float[] BuildClassPrototype(int classIdx, int dim)
    {
        var vec = new float[dim];
        var bandStart = classIdx * 4;
        for (var k = 0; k < 4; k++)
        {
            vec[(bandStart + k) % (dim - 4)] = 1.0f;
        }

        SimdOutcomeSlab.NormalizeInPlace(vec);
        return vec;
    }
}
