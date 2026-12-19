namespace DigitalBrain.Runtime.Orleans.Synapses;

public sealed class RetentionOptions
{
    public TimeSpan HistoryWindowAge { get; set; } = TimeSpan.FromDays(7);

    public int HistoryWindowSignals { get; set; } = 10_000;

    public TimeSpan StaleCursorAfter { get; set; } = TimeSpan.FromDays(7);

    public TimeSpan ReconcileEvery { get; set; } = TimeSpan.FromMinutes(5);
}
