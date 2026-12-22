using DigitalBrain.Engine.Serialization;

namespace DigitalBrain.Testing;

public sealed record BrainReplayDiff(
    Signal BenchmarkSignal,
    IReadOnlyList<Impulse<Signal>> CurrentOutputs,
    IReadOnlyList<Impulse<Signal>> CandidateOutputs,
    bool OutputsMatch);

public static class BrainReplayTester
{
    public static async ValueTask<IReadOnlyList<BrainReplayDiff>> ReplayAsync(
        IBrain currentBrain,
        IBrain candidateBrain,
        IReadOnlyList<Signal> benchmarkSignals,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(currentBrain);
        ArgumentNullException.ThrowIfNull(candidateBrain);
        ArgumentNullException.ThrowIfNull(benchmarkSignals);

        var diffs = new List<BrainReplayDiff>(benchmarkSignals.Count);
        for (var i = 0; i < benchmarkSignals.Count; i++)
        {
            var signal = benchmarkSignals[i];
            var currentOutputs = await CollectWaveAsync(currentBrain, signal, ct);
            var candidateOutputs = await CollectWaveAsync(candidateBrain, signal, ct);
            diffs.Add(new BrainReplayDiff(signal, currentOutputs, candidateOutputs, OutputsEqual(currentOutputs, candidateOutputs)));
        }

        return diffs;
    }

    private static async ValueTask<IReadOnlyList<Impulse<Signal>>> CollectWaveAsync(
        IBrain brain,
        Signal signal,
        CancellationToken ct)
    {
        var outputs = new List<Impulse<Signal>>();
        await foreach (var impulse in brain.PropagateAsync(signal, ct))
        {
            outputs.Add(impulse);
        }

        return outputs;
    }

    private static bool OutputsEqual(
        IReadOnlyList<Impulse<Signal>> a,
        IReadOnlyList<Impulse<Signal>> b)
    {
        if (a.Count != b.Count) { return false; }
        for (var i = 0; i < a.Count; i++)
        {
            if (a[i].Cause != b[i].Cause) { return false; }
            if ((a[i].Source?.Type, a[i].Source?.Key) != (b[i].Source?.Type, b[i].Source?.Key)) { return false; }
            if (!Equals(a[i].Signal, b[i].Signal) && CauseHasher.FromSignal(a[i].Signal) != CauseHasher.FromSignal(b[i].Signal)) { return false; }
        }

        return true;
    }
}
