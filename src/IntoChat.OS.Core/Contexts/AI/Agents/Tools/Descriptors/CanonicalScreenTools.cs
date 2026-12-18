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
        "Create, fork, and immediately open a live interactive app, calculator, widget, or screen from a ComposedViewSpec JSON or compact <a2ui>...</a2ui> Express DSL (Control/*, Data/*, Display/* nodes + actions).";

    public const string ListDescription =
        "List all open and available screens (built-in apps, dynamic screens, runtime units) with pending approval counts.";

    public const string ReadDescription =
        "Read a screen's rendered UI view, interactive controls list, generation token, and pending approvals.";

    public const string ActDescription =
        "Click or submit an interactive control on a screen by its key from screen_read, returning the updated snapshot.";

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
