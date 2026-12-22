using DigitalBrain.State;

namespace DigitalBrain.Brains;

[ExportableState]
public sealed record BrainState(Owner Owner, DateTimeOffset CreatedAt)
{
    public BrainResidency? Residency { get; init; }
}
