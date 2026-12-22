namespace DigitalBrain.Capabilities.Compute;

public sealed record Trace
{
    public required string TraceId { get; init; }
    public required string PayerAccountId { get; init; }
    public required string BrainId { get; init; }
    public required NeuronId Origin { get; init; }
    public long? BudgetMicros { get; init; }
}
