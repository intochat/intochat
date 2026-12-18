namespace IntoChat.OS.Modules.AI.Agents.Tools;

/// <summary>
/// Canonical tool descriptor (name + description) shared across in-process agent tools and MCP server tool surfaces.
/// </summary>
public readonly record struct CanonicalToolDescriptor(string Name, string Description);

/// <summary>
/// Single source of truth for VibeOS screen tool names and descriptions shared by
/// <c>AgentToolSet</c> (in-process Ino) and <c>ScreenTools</c> (MCP server) so the two
/// surfaces never drift.
/// </summary>
public static class CanonicalScreenTools
{
    public const string ComposeName = "screen_compose";
    public const string ListName = "screen_list";
    public const string ReadName = "screen_read";
    public const string ActName = "screen_act";

    public const string ComposeDescription =
        "Compose and open a live interactive VibeOS dynamic screen (screen.dynamic) from a ComposedViewSpec JSON constrained to the runtime DesignComponentCatalog allow-list (Control/*, Data/*, Display/* + IcSemantic tokens) and explicit ActionBinding[] entries.";

    public const string ListDescription =
        "List all open and available VibeOS screens (built-in apps, open workspace surfaces, dynamic screens, confirmations, and deployed runtime units) with pending approval counts.";

    public const string ReadDescription =
        "Read a VibeOS screen's current rendered UI view, flat interactive controls list, generation token, and pending approvals. A pending approval is the person's to answer in the shell; no tool answers it.";

    public const string ActDescription =
        "Click or submit an interactive control (button click, field submit, navigation item) on a VibeOS screen by its key from screen_read's controls, returning the updated screen snapshot.";

    /// <summary>
    /// All canonical screen tool descriptors in registration order.
    /// </summary>
    public static readonly IReadOnlyList<CanonicalToolDescriptor> All =
    [
        new(ComposeName, ComposeDescription),
        new(ListName, ListDescription),
        new(ReadName, ReadDescription),
        new(ActName, ActDescription),
    ];
}
