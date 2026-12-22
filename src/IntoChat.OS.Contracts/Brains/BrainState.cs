using IntoChat.OS.State;

namespace IntoChat.OS.Brains;

[ExportableState]
public sealed record BrainState(Owner Owner, DateTimeOffset CreatedAt)
{
    public BrainResidency? Residency { get; init; }
}
