namespace IntoChat.Modules.AI.Agents.Tools;

public readonly record struct CanonicalToolDescriptor(string Name, string Description);

public static class CanonicalScreenTools
{
    public const string ComposeName = "screen_compose";
    public const string ListName = "screen_list";
    public const string ReadName = "screen_read";
    public const string ActName = "screen_act";

    public const string ComposeDescription =
        "Create, update, and immediately open a live IntoChat app (AppNeuron + ViewNeuron + reactive DigitalBrain INeuron/Signal script compiled via IntoChat.Worker and rendered by IntoChat.UI).";

    public const string ListDescription =
        "List all open and available screens (built-in apps, dynamic screens, runtime units) with pending approval counts.";

    public const string ReadDescription =
        "Read a screen's rendered UI view, interactive controls list, generation token, and pending approvals.";

    public const string ActDescription =
        "Click or submit an interactive control on a screen by its key from screen_read, returning the updated snapshot.";

    public static readonly IReadOnlyList<CanonicalToolDescriptor> All =
    [
        new(ComposeName, ComposeDescription),
        new(ListName, ListDescription),
        new(ReadName, ReadDescription),
        new(ActName, ActDescription),
    ];
}
