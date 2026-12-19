using DigitalBrain.Kernel;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Runtime.Orleans.Synapses;

internal sealed class RetentionPolicy(IOptions<RetentionOptions> options, TimeProvider time, ISynapseCursorLookup cursors) : IRetentionPolicy
{
    public TimeProvider Time { get; } = time;

    public async ValueTask<long> FloorFor(string brainKey, NeuronId publisher, long last, Func<TimeSpan, long> countNewerThan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(countNewerThan);
        ct.ThrowIfCancellationRequested();
        var lowest = await cursors.LowestLive(brainKey, publisher).ConfigureAwait(false);
        return Floor(options.Value, last, countNewerThan, lowest);
    }

    internal static long Floor(RetentionOptions o, long last, Func<TimeSpan, long> countNewerThan, long? lowestLive)
        => RetentionMath.Floor(last, o.HistoryWindowSignals, countNewerThan(o.HistoryWindowAge), lowestLive);
}

internal sealed class DefaultRetentionPolicy(IOptions<RetentionOptions> options) : IRetentionPolicy
{
    public ValueTask<long> FloorFor(string brainKey, NeuronId publisher, long last, Func<TimeSpan, long> countNewerThan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(countNewerThan);
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(RetentionPolicy.Floor(options.Value, last, countNewerThan, null));
    }
}
