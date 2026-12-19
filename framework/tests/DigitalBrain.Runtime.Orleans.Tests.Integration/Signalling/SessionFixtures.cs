using DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;
using DigitalBrain.Runtime.Orleans.Tests.Integration.Synapses;
using DigitalBrain.Testing;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Signalling;

public class SessionSilo : SynapseSilo
{
    protected override IReadOnlyDictionary<string, string?> Configuration { get; } = new Dictionary<string, string?>
    {
        [RuntimeOptions.Default.SignallingSection + ":SessionSweepEvery"] = "00:00:00.200",
    };
}

public sealed class SessionTtlSilo : SessionSilo;

internal static class Sessions
{
    public static Task Until(Func<Task<bool>> condition, CancellationToken ct, int seconds = 15)
        => AsyncWait.EventuallyAsync(condition, TimeSpan.FromSeconds(seconds), ct: ct);
}
