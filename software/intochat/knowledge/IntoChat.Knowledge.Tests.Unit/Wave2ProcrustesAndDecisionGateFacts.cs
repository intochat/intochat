using System.Diagnostics;
using System.Numerics.Tensors;
using DigitalBrain;
using IntoChat.Knowledge.Engine;
using IntoChat.Modules.AI.Decisions;
using Xunit;

namespace IntoChat.Knowledge.Tests.Unit;

public sealed class Wave2ProcrustesAndDecisionGateFacts
{
    [Fact]
    public void Procrustes_AlignsRotatedEmbedderSpace_PreservingCosineAbove098()
    {
        const int dim = ProcrustesAligner.CanonicalDim;
        const int count = ProcrustesAligner.LandmarkCount;
        var reference = ProcrustesAligner.ReferenceLandmarks.Span;

        var rotation = BuildBlockOrthogonalRotation(dim, blockSize: 8);
        var rotatedLandmarks = new float[count * dim];
        for (var i = 0; i < count; i++)
        {
            var aligned = ProcrustesAligner.Align(rotation, reference.Slice(i * dim, dim), dim);
            aligned.CopyTo(rotatedLandmarks.AsSpan(i * dim, dim));
        }

        // Warm up JIT, then measure fit latency (< 5 ms).
        _ = ProcrustesAligner.FitOrthogonalMatrix(rotatedLandmarks, reference, count, dim);
        var start = Stopwatch.GetTimestamp();
        var fitted = ProcrustesAligner.FitOrthogonalMatrix(rotatedLandmarks, reference, count, dim);
        var fitMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        var minCosine = 1.0f;
        for (var i = 0; i < count; i++)
        {
            var probe = rotatedLandmarks.AsSpan(i * dim, dim).ToArray();
            ProcrustesAligner.AlignInPlace(fitted, probe, dim);
            var cos = TensorPrimitives.CosineSimilarity(probe, reference.Slice(i * dim, dim));
            if (cos < minCosine) { minCosine = cos; }
        }

        Assert.True(minCosine >= 0.98f, $"Expected min cosine >= 0.98, got {minCosine:F4}");
        Assert.True(fitMs < 5.0, $"Expected Procrustes fit < 5.0 ms, got {fitMs:F3} ms");
    }

    [Fact]
    public async Task DecisionGate_System1Latency_MeetsM3P50Under1msAndP99Under5ms()
    {
        var host = new DecisionGateHost(TimeProvider.System);
        var brain = new BrainId("brain-m3");
        const int dim = 384;
        var proto = MakeUnitVector(dim, seed: 7);
        var head = new CompiledDecisionHeadDto(
            "head-m3", "routing", "venn-system1", "canonical-384", 1, "procrustes-v1",
            dim, ["fast_reply"], proto, [0.2f], 1.0f, 0.5f, 0.01, true, "sha");

        var ct = TestContext.Current.CancellationToken;
        await host.MountSkillHeadAsync(brain, "skill.fast", head, ct: ct);
        var stimulus = new DecisionStimulus("routing", "ping", ["fast_reply"], proto);

        // Warm up JIT.
        for (var i = 0; i < 10; i++)
        {
            _ = await host.EvaluateAsync(brain, stimulus, ct);
        }

        var latencies = new double[200];
        for (var i = 0; i < latencies.Length; i++)
        {
            var res = await host.EvaluateAsync(brain, stimulus, ct);
            Assert.False(res.Abstained);
            Assert.Equal("fast_reply", res.ChosenAction);
            latencies[i] = res.ElapsedMs;
        }

        Array.Sort(latencies);
        var p50 = latencies[(int)(latencies.Length * 0.50)];
        var p99 = latencies[(int)(latencies.Length * 0.99)];

        Assert.True(p50 < 1.0, $"Expected P50 < 1.0 ms, got {p50:F4} ms");
        Assert.True(p99 < 5.0, $"Expected P99 < 5.0 ms, got {p99:F4} ms");
    }

    [Fact]
    public async Task DecisionGate_VennAbersCalibration_MeetsM6EceAndZeroFoilFalsePositives()
    {
        var host = new DecisionGateHost(TimeProvider.System);
        var brain = new BrainId("brain-m6");
        const int dim = 32;
        var positiveProto = MakeUnitVector(dim, seed: 42);

        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < 32; i++)
        {
            var posVec = PerturbUnitVector(positiveProto, seed: 100 + i, noiseScale: 0.08f);
            await host.RecordOutcomeAsync(brain, new DecisionOutcome("safety", "approve", "allow", 1.0, posVec), ct);

            var negVec = MakeOrthogonalFoil(positiveProto, seed: 500 + i);
            await host.RecordOutcomeAsync(brain, new DecisionOutcome("safety", "foil", "allow", -1.0, negVec), ct);
        }

        var compiled = await host.CompileHeadAsync(brain, "safety", ct);
        Assert.True(compiled.IsCalibrated);
        Assert.True(compiled.ReportEce <= 0.03, $"Expected ECE <= 0.03, got {compiled.ReportEce:F4}");

        var falsePositives = 0;
        for (var i = 0; i < 32; i++)
        {
            var foil = MakeOrthogonalFoil(positiveProto, seed: 900 + i);
            var res = await host.EvaluateAsync(brain, new DecisionStimulus("safety", $"foil-{i}", ["allow"], foil), ct);
            if (!res.Abstained) { falsePositives++; }
        }

        Assert.Equal(0, falsePositives);
    }

    [Fact]
    public async Task DecisionGate_SkillHeadLifecycle_MountInhibitRemove()
    {
        var host = new DecisionGateHost(TimeProvider.System);
        var brain = new BrainId("brain-lifecycle");
        const int dim = 16;
        var proto = MakeUnitVector(dim, seed: 13);
        var head = new CompiledDecisionHeadDto(
            "head-skill", "ops.deploy", "skill-overlay", "canonical-384", 1, "procrustes-v1",
            dim, ["deploy"], proto, [0.3f], 1.0f, 0.5f, 0.0, false, "sha-1");

        var ct = TestContext.Current.CancellationToken;
        await host.MountSkillHeadAsync(brain, "skill.ops", head, ct: ct);
        var heads = await host.ReadHeadsAsync(brain, ct);
        Assert.Single(heads);
        Assert.Equal("skill.ops", heads[0].OwnerSkillId);

        var active = await host.EvaluateAsync(brain, new DecisionStimulus("ops.deploy", "ship", ["deploy"], proto), ct);
        Assert.False(active.Abstained);
        Assert.Equal("deploy", active.ChosenAction);

        await host.InhibitSkillHeadAsync(brain, "skill.ops", inhibited: true, ct);
        var inhibited = await host.EvaluateAsync(brain, new DecisionStimulus("ops.deploy", "ship", ["deploy"], proto), ct);
        Assert.True(inhibited.Abstained);

        await host.InhibitSkillHeadAsync(brain, "skill.ops", inhibited: false, ct);
        var restored = await host.EvaluateAsync(brain, new DecisionStimulus("ops.deploy", "ship", ["deploy"], proto), ct);
        Assert.False(restored.Abstained);

        await host.RemoveSkillHeadAsync(brain, "skill.ops", ct);
        Assert.Empty(await host.ReadHeadsAsync(brain, ct));
    }

    private static float[] BuildBlockOrthogonalRotation(int dim, int blockSize)
    {
        var matrix = new float[dim * dim];
        for (var i = 0; i < dim; i++) { matrix[i * dim + i] = 1f; }

        for (var offset = 0; offset + 1 < dim; offset += blockSize)
        {
            var size = Math.Min(blockSize, dim - offset);
            for (var p = 0; p < size - 1; p += 2)
            {
                var angle = 0.35f + 0.07f * ((offset + p) % 11);
                var c = MathF.Cos(angle);
                var s = MathF.Sin(angle);
                var i0 = offset + p;
                var i1 = offset + p + 1;
                matrix[i0 * dim + i0] = c;
                matrix[i0 * dim + i1] = -s;
                matrix[i1 * dim + i0] = s;
                matrix[i1 * dim + i1] = c;
            }
        }

        return matrix;
    }

    private static float[] MakeUnitVector(int dim, int seed)
    {
        var rng = new Random(seed);
        var v = new float[dim];
        for (var i = 0; i < dim; i++) { v[i] = (float)(rng.NextDouble() * 2.0 - 1.0); }
        Normalize(v);
        return v;
    }

    private static float[] PerturbUnitVector(float[] baseVec, int seed, float noiseScale)
    {
        var rng = new Random(seed);
        var v = new float[baseVec.Length];
        for (var i = 0; i < v.Length; i++) { v[i] = baseVec[i] + (float)(rng.NextDouble() * 2.0 - 1.0) * noiseScale; }
        Normalize(v);
        return v;
    }

    private static float[] MakeOrthogonalFoil(float[] positiveProto, int seed)
    {
        var v = MakeUnitVector(positiveProto.Length, seed);
        var dot = TensorPrimitives.Dot(v, positiveProto);
        for (var i = 0; i < v.Length; i++) { v[i] -= (dot + 0.6f) * positiveProto[i]; }
        Normalize(v);
        return v;
    }

    private static void Normalize(float[] v)
    {
        var norm = TensorPrimitives.Norm(v);
        if (norm > 1e-6f) { TensorPrimitives.Divide(v, norm, v); }
    }
}
