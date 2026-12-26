using IntoChat.Sdk.Memory;

namespace IntoChat.Software.Memory.Internal;

internal static class VerbatimGroundingGate
{
    private static readonly HashSet<string> GroundedKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "decision",
        "episode",
        "fact",
        "rule",
        "commitment",
    };

    public static void Validate(MemoryDraft draft, bool requireVerbatimGrounding)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (!requireVerbatimGrounding || !GroundedKinds.Contains(draft.Kind))
        {
            return;
        }

        var hasStorageRef = draft.GroundingRefs is { Length: > 0 };
        var hasQuote = !string.IsNullOrWhiteSpace(draft.VerbatimQuote);
        if (!hasStorageRef && !hasQuote)
        {
            throw new InvalidOperationException(
                $"Memory kind '{draft.Kind}' requires at least one StorageRef or a non-empty verbatim quote.");
        }
    }
}
