using DigitalBrain;
using DigitalBrain.UI;

namespace IntoChat.OS.UI.Dispatch;

internal static class NodeOwnerNormalizer
{
    public static Node Normalize(Node node, string owner)
        => NormalizeContainer(node, owner) ?? NormalizeRichCard(node, owner) ?? NormalizeControl(node, owner) ?? node;

    private static Node? NormalizeContainer(Node node, string owner) => node switch
    {
        Column col => col with { Children = NormalizeList(col.Children, owner) },
        Row row => row with { Children = NormalizeList(row.Children, owner) },
        Grid grid => grid with { Children = NormalizeList(grid.Children, owner) },
        SplitPane split => split with { Leading = Normalize(split.Leading, owner), Trailing = Normalize(split.Trailing, owner) },
        Surface surface => surface with { Children = NormalizeList(surface.Children, owner) },
        Card card => card with
        {
            Children = NormalizeList(card.Children, owner),
            Header = card.Header is null ? null : Normalize(card.Header, owner),
            Footer = card.Footer is null ? null : Normalize(card.Footer, owner),
        },
        AppShellNode shell => shell with
        {
            Sidebar = shell.Sidebar is null ? null : Normalize(shell.Sidebar, owner),
            Body = Normalize(shell.Body, owner),
            Toolbar = shell.Toolbar is null ? null : Normalize(shell.Toolbar, owner),
            Inspector = shell.Inspector is null ? null : Normalize(shell.Inspector, owner),
        },
        _ => null,
    };

    private static Node? NormalizeRichCard(Node node, string owner) => node switch
    {
        Conversation conv => conv with
        {
            Composer = conv.Composer with { OnSubmit = NormalizeCommand(conv.Composer.OnSubmit, owner)!, OnClearContext = NormalizeCommand(conv.Composer.OnClearContext, owner) },
            Waiting = conv.Waiting is null ? null : Normalize(conv.Waiting, owner),
            Messages = [.. conv.Messages.Select(m => m.Cards is null ? m : m with { Cards = NormalizeList(m.Cards, owner) })],
        },
        ChoiceCardNode choice => choice with { Options = [.. choice.Options.Select(o => o.Pick is null ? o : o with { Pick = NormalizeButton(o.Pick, owner) })] },
        DraftCardNode draft => draft with { Send = NormalizeButtonOrNull(draft.Send, owner), Discard = NormalizeButtonOrNull(draft.Discard, owner) },
        RecordCardNode record => record with { Open = NormalizeButtonOrNull(record.Open, owner) },
        SecretCardNode secret => secret with { Enter = NormalizeButtonOrNull(secret.Enter, owner), Skip = NormalizeButtonOrNull(secret.Skip, owner) },
        JobCardNode job => job with { Cancel = NormalizeButtonOrNull(job.Cancel, owner), OpenArtifact = NormalizeButtonOrNull(job.OpenArtifact, owner) },
        _ => null,
    };

    private static Node? NormalizeControl(Node node, string owner) => node switch
    {
        Field field => field with { OnSubmit = NormalizeCommand(field.OnSubmit, owner) },
        Button btn => btn with { Command = NormalizeCommand(btn.Command, owner) },
        IconButton icon => icon with { Command = NormalizeCommand(icon.Command, owner) },
        InfoBar bar => bar with { Close = NormalizeCommand(bar.Close, owner), Action = NormalizeButtonOrNull(bar.Action, owner) },
        NavItemNode nav => nav with { Command = NormalizeCommand(nav.Command, owner) },
        AppTileNode tile => tile with { Command = NormalizeCommand(tile.Command, owner) },
        ErrorLineNode error => error with { Action = NormalizeButtonOrNull(error.Action, owner) },
        EmptyStateNode empty => empty with { Suggestions = empty.Suggestions is null ? null : NormalizeButtonList(empty.Suggestions, owner) },
        ActionRowNode actionRow => actionRow with { Actions = NormalizeList(actionRow.Actions, owner) },
        ErrorBoundaryNode boundary => boundary with { Retry = NormalizeButtonOrNull(boundary.Retry, owner) },
        _ => null,
    };

    private static Button NormalizeButton(Button button, string owner) => (Button)Normalize(button, owner);

    private static Button? NormalizeButtonOrNull(Button? button, string owner)
        => button is null ? null : NormalizeButton(button, owner);

    private static IReadOnlyList<Button> NormalizeButtonList(IReadOnlyList<Button> buttons, string owner)
    {
        if (buttons.Count == 0) { return buttons; }
        var normalized = new Button[buttons.Count];
        var changed = false;
        for (var i = 0; i < buttons.Count; i++)
        {
            var next = NormalizeButton(buttons[i], owner);
            if (!ReferenceEquals(next, buttons[i])) { changed = true; }
            normalized[i] = next;
        }
        return changed ? normalized : buttons;
    }

    private static IReadOnlyList<Node> NormalizeList(IReadOnlyList<Node> children, string owner)
    {
        if (children.Count == 0) { return children; }
        var normalized = new Node[children.Count];
        var changed = false;
        for (var i = 0; i < children.Count; i++)
        {
            var next = Normalize(children[i], owner);
            if (!ReferenceEquals(next, children[i])) { changed = true; }
            normalized[i] = next;
        }
        return changed ? normalized : children;
    }

    private static Command? NormalizeCommand(Command? command, string owner)
    {
        if (command is null || command.Target.StartsWith('/')) { return command; }
        return string.IsNullOrWhiteSpace(command.Target) || string.Equals(command.Target, owner, StringComparison.Ordinal)
            ? command with { Target = "." }
            : command;
    }
}
