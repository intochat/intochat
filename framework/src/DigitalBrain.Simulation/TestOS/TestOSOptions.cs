namespace DigitalBrain.Testing;

public sealed class TestOSOptions
{
    public BrainId DefaultBrain { get; set; } = new("owner");

    public int HistoryWindowSignals { get; set; } = 10_000;

    public TimeSpan HistoryWindowAge { get; set; } = TimeSpan.FromDays(7);

    public TimeSpan StaleCursorAfter { get; set; } = TimeSpan.FromDays(7);

    public bool DuplicateDelivery { get; set; }

    public TimeSpan CallTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public DateTimeOffset? Start { get; set; }

    public IServiceProvider? Services { get; set; }

    public Func<NeuronId, Signal, Task>? BeforeGateCommit { get; set; }
}

internal sealed class EmptyServices : IServiceProvider
{
    internal static readonly EmptyServices Instance = new();

    public object? GetService(Type serviceType) => null;
}
