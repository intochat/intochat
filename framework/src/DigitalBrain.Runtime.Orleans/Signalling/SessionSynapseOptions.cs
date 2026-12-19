namespace DigitalBrain.Runtime.Orleans.Signalling;

public sealed class SessionSynapseOptions
{
    public TimeSpan SessionTtl { get; set; } = TimeSpan.FromMinutes(10);

    public TimeSpan SessionSweepEvery { get; set; } = TimeSpan.FromMinutes(1);

    public TimeSpan NextTimeout { get; set; } = TimeSpan.FromSeconds(20);

    public int MaxSessionSynapses { get; set; } = 256;

    public int MaxBatchSignals { get; set; } = 256;

    public int MaxPendingSignals { get; set; } = 4096;
}
