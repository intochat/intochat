using IntoChat.State;

namespace IntoChat.Brains;

[ExportableState]
public sealed record BrainState(Owner Owner, DateTimeOffset CreatedAt)
{
    public BrainResidency? Residency { get; init; }
}
