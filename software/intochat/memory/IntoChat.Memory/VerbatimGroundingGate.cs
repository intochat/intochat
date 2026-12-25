namespace IntoChat.Memory;

internal static class VerbatimGroundingGate
{
    public static bool RequiresGrounding(MemoryKind kind)
        => kind is MemoryKind.Fact or MemoryKind.Decision or MemoryKind.Commitment;

    public static bool IsGrounded(MemoryItem item)
        => !string.IsNullOrWhiteSpace(item.InformationCid);

    public static void Enforce(MemoryItem item, bool requireVerbatimGrounding)
    {
        if (!requireVerbatimGrounding)
        {
            return;
        }

        if (RequiresGrounding(item.Kind) && !IsGrounded(item))
        {
            throw new InvalidOperationException(
                $"Memory item '{item.Id}' of kind '{item.Kind}' requires a non-empty InformationCid when RequireVerbatimGrounding is enabled.");
        }
    }
}
