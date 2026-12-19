using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.Apps;

public static class InoNodeCard
{
    public const int MaxBytes = 16_384;
    public const int MaxDepth = 12;
    public const int MaxPostBackChars = 2_000;
    public const string PostBackSignal = "control.submitText";
    public const string PostBackTarget = ".";

    private static readonly FrozenSet<string> AllowedKinds = new[]
    {
        "column", "row", "grid", "splitPane", "surface", "divider", "spacer", "collection",
        "heading", "text", "markdown", "image", "jsonTree", "badge", "tagPill", "keyCap",
        "field", "progress", "infoBar", "toast", "card", "button", "dataTable", "chart",
        "approvalCard", "choiceCard", "draftCard", "recordCard", "secretCard", "jobCard",
        "brainScene", "appShell", "navItem", "statCard", "conversation", "errorLine",
        "emptyState", "metricTile", "appTile", "diffCard", "settingsPage", "settingsSection",
        "settingRow", "threadRow", "masterDetail", "workbenchPage", "lottie", "codeBlock",
        "actionRow", "errorBoundary", "masteryBadge",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenDictionary<Type, string> KindByType = ViewNodeAttribute.DiscoverAll()
        .ToFrozenDictionary(static kv => kv.Value, static kv => kv.Key);

    public static bool TryRead(string? json, [NotNullWhen(true)] out Node? node, [NotNullWhen(false)] out string? refusal)
    {
        node = null;
        if (string.IsNullOrWhiteSpace(json)) { refusal = "Node JSON is empty."; return false; }
        var byteCount = Encoding.UTF8.GetByteCount(json);
        if (byteCount > MaxBytes) { refusal = $"Node JSON is {byteCount} bytes, which exceeds the {MaxBytes}-byte (16 KiB) limit."; return false; }
        if (!TryDeserializeNode(json, out var parsed, out refusal) || ValidateNode(parsed, 1, out refusal)) { return false; }
        node = parsed;
        refusal = null;
        return true;
    }

    private static bool TryDeserializeNode(string json, [NotNullWhen(true)] out Node? node, [NotNullWhen(false)] out string? refusal)
    {
        node = null;
        try
        {
            node = RuntimeProtocol.Deserialize(Encoding.UTF8.GetBytes(json), typeof(Node)) as Node;
            refusal = node is null ? "Node JSON did not deserialize to a UI node." : null;
            return node is not null;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException) { refusal = FormatJsonError(error); return false; }
        catch (ArgumentException error) { refusal = $"Invalid node: {error.Message}"; return false; }
        catch (TargetInvocationException error) when (error.InnerException is ArgumentException argError) { refusal = $"Invalid node: {argError.Message}"; return false; }
    }

    private static string FormatJsonError(Exception error)
        => error.Message.Contains("discriminator", StringComparison.OrdinalIgnoreCase)
            || error.Message.Contains("derived", StringComparison.OrdinalIgnoreCase)
            ? $"Unknown or unsupported node kind in JSON: {error.Message}"
            : $"Invalid JSON: {error.Message}";

    private static bool ValidateNode(Node node, int depth, [NotNullWhen(true)] out string? refusal)
    {
        if (depth > MaxDepth) { refusal = $"Node tree exceeds the maximum depth of {MaxDepth}."; return true; }
        return ValidateKindAndActions(node, out refusal) || ValidateCardLists(node, out refusal) || ValidateContainer(node, depth, out refusal);
    }

    private static bool ValidateKindAndActions(Node node, [NotNullWhen(true)] out string? refusal)
    {
        if (!KindByType.TryGetValue(node.GetType(), out var kind) || !AllowedKinds.Contains(kind))
        {
            refusal = kind switch
            {
                "neuronRef" or "webBrowser" => $"Node kind '{kind}' is not allowed in chat cards.",
                "iconButton" or "intent" => "Interactive actions (buttons, intents, emits, commands, or submits) are not allowed in chat cards.",
                _ when kind?.EndsWith("View", StringComparison.Ordinal) == true => "Interactive control view nodes are not allowed: interactive actions are forbidden in chat cards.",
                _ => $"Node kind '{kind ?? node.GetType().Name}' is not allowed in chat cards.",
            };
            return true;
        }
        refusal = node switch
        {
            Field { OnSubmit: not null } => "Field submit actions (onSubmit) are not allowed in chat cards.",
            NavItemNode nav when nav.Command is not null || !string.IsNullOrWhiteSpace(nav.Action) => "NavItem actions are not allowed in chat cards.",
            AppTileNode { Command: not null } => "AppTile actions are not allowed in chat cards.",
            InfoBar bar when bar.Close is not null || bar.Action is not null => "InfoBar actions (action or close) are not allowed in chat cards.",
            DraftCardNode draft when draft.Send is not null || draft.Discard is not null => "DraftCard actions (send or discard) are not allowed in chat cards.",
            SecretCardNode secret when secret.Enter is not null || secret.Skip is not null => "SecretCard actions (enter or skip) are not allowed in chat cards.",
            ErrorLineNode { Action: not null } => "ErrorLine actions are not allowed in chat cards.",
            EmptyStateNode { Suggestions.Count: > 0 } => "EmptyState suggestion actions are not allowed in chat cards.",
            MetricTileNode { Actions.Count: > 0 } => "MetricTile actions are not allowed in chat cards.",
            _ => null,
        };
        return refusal is not null || (node is Button button && ValidateButton(button, out refusal));
    }

    private static bool ValidateCardLists(Node node, [NotNullWhen(true)] out string? refusal)
    {
        refusal = node switch
        {
            ApprovalCardNode { Resolve: not null } => "ApprovalCard resolve actions are not allowed in chat cards.",
            ApprovalCardNode a when a.Rows is null || a.Rows.Any(static r => r is null) => "Node 'approvalCard' requires a non-null 'rows' array.",
            ChoiceCardNode c when c.Options is null || c.Options.Any(static o => o is null) => "Node 'choiceCard' requires a non-null 'options' array.",
            ChoiceCardNode c when c.Options.Any(static o => o.Pick is not null) => "ChoiceCard pick actions are not allowed in chat cards.",
            RecordCardNode { Open: not null } => "RecordCard open actions are not allowed in chat cards.",
            RecordCardNode r when r.Fields is null || r.Fields.Any(static f => f is null) => "Node 'recordCard' requires a non-null 'fields' array.",
            JobCardNode { Cancel: not null } => "JobCard cancel actions are not allowed in chat cards.",
            JobCardNode j when j.Steps is null || j.Steps.Any(static s => s is null) => "Node 'jobCard' requires a non-null 'steps' array.",
            BrainSceneNode s when s.Nodes is null || s.Synapses is null || s.Nodes.Any(static n => n is null) || s.Synapses.Any(static x => x is null)
                => "Node 'brainScene' requires non-null 'nodes' and 'synapses' arrays.",
            BrainSceneNode s when s.Nodes.Any(static n => n.Select is not null) => "BrainScene select actions are not allowed in chat cards.",
            DataTable t when t.Columns is null || t.Rows is null || t.Rows.Any(static r => r is null) => "Node 'dataTable' requires non-null 'columns' and 'rows' arrays.",
            Chart c when c.Points is null || c.Points.Any(static p => p is null) => "Node 'chart' requires a non-null 'points' array.",
            Collection c when c.Entries is null || c.Entries.Any(static e => e is null) => "Node 'collection' requires a non-null 'entries' array.",
            DiffCardNode d when d.Files is null || d.Files.Any(static f => f is null || f.Hunks is null || f.Hunks.Any(static h => h is null || h.Lines is null))
                => "Node 'diffCard' requires non-null 'files', 'hunks', and 'lines' arrays.",
            _ => null,
        };
        return refusal is not null;
    }

    private static bool ValidateContainer(Node node, int depth, [NotNullWhen(true)] out string? refusal)
    {
        switch (node)
        {
            case Column col: return ValidateChildren(col.Children, depth + 1, "column", out refusal);
            case Row row: return ValidateChildren(row.Children, depth + 1, "row", out refusal);
            case Grid grid: return ValidateChildren(grid.Children, depth + 1, "grid", out refusal);
            case Surface surface: return ValidateChildren(surface.Children, depth + 1, "surface", out refusal);
            case Card card: return ValidateOptional(card.Header, depth + 1, out refusal) || ValidateOptional(card.Footer, depth + 1, out refusal) || ValidateChildren(card.Children, depth + 1, "card", out refusal);
            case SplitPane split when split.Leading is null || split.Trailing is null: refusal = "Node 'splitPane' requires both 'leading' and 'trailing' child nodes."; return true;
            case SplitPane split: return ValidateNode(split.Leading!, depth + 1, out refusal) || ValidateNode(split.Trailing!, depth + 1, out refusal);
            case AppShellNode { Body: null }: refusal = "Node 'appShell' requires a 'body' child node."; return true;
            case AppShellNode shell: return ValidateOptional(shell.Sidebar, depth + 1, out refusal) || ValidateNode(shell.Body!, depth + 1, out refusal) || ValidateOptional(shell.Toolbar, depth + 1, out refusal) || ValidateOptional(shell.Inspector, depth + 1, out refusal);
            case Conversation conv: return ValidateConversation(conv, depth, out refusal);
            default: refusal = null; return false;
        }
    }

    private static bool ValidateOptional(Node? child, int depth, [NotNullWhen(true)] out string? refusal)
    {
        if (child is not null) { return ValidateNode(child, depth, out refusal); }
        refusal = null;
        return false;
    }

    private static bool ValidateConversation(Conversation conv, int depth, [NotNullWhen(true)] out string? refusal)
    {
        if (conv.Composer?.OnSubmit is not null || conv.Stop is not null) { refusal = "Conversation actions (submit or stop) are not allowed in chat cards."; return true; }
        if (conv.Messages is null) { refusal = "Node 'conversation' requires a 'messages' array."; return true; }
        return ValidateOptional(conv.Waiting, depth + 1, out refusal) || ValidateOptional(conv.Error, depth + 1, out refusal)
            || ValidateOptional(conv.Empty, depth + 1, out refusal) || ValidateMessages(conv.Messages, depth + 1, out refusal);
    }

    private static bool ValidateButton(Button button, [NotNullWhen(true)] out string? refusal)
    {
        if (button.Intent is not null || button.Command is not { } command
            || !string.Equals(command.Target, PostBackTarget, StringComparison.Ordinal)
            || !string.Equals(command.Signal, PostBackSignal, StringComparison.Ordinal)
            || command.Args is not { } args || !IsValidPostBackArgs(args))
        { refusal = "Button action is not allowed in chat cards: only command {target:'.', signal:'control.submitText', args:{value:1..2000 chars}} is permitted."; return true; }
        if (string.IsNullOrWhiteSpace(button.Key) || string.IsNullOrWhiteSpace(button.Label))
        { refusal = "Post-back button action requires a non-empty 'key' and 'label'."; return true; }
        refusal = null;
        return false;
    }

    private static bool IsValidPostBackArgs(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object) { return false; }
        string? value = null;
        var count = 0;
        foreach (var prop in args.EnumerateObject())
        {
            count++;
            if (!string.Equals(prop.Name, "value", StringComparison.Ordinal) || prop.Value.ValueKind != JsonValueKind.String) { return false; }
            value = prop.Value.GetString();
        }
        return count == 1 && !string.IsNullOrWhiteSpace(value) && value.Length is >= 1 and <= MaxPostBackChars;
    }

    private static bool ValidateChildren(IReadOnlyList<Node>? children, int depth, string kind, [NotNullWhen(true)] out string? refusal)
    {
        if (children is null) { refusal = $"Node '{kind}' requires a 'children' array."; return true; }
        foreach (var child in children)
        {
            if (child is null) { refusal = $"Node '{kind}' contains a null child."; return true; }
            if (ValidateNode(child, depth, out refusal)) { return true; }
        }
        refusal = null;
        return false;
    }

    private static bool ValidateMessages(IReadOnlyList<MessageNode> messages, int depth, [NotNullWhen(true)] out string? refusal)
    {
        foreach (var message in messages)
        {
            if (message is null) { refusal = "Node 'conversation' contains a null message."; return true; }
            if (message.Retry is not null) { refusal = "Message retry actions are not allowed in chat cards."; return true; }
            if (ValidateOptional(message.Error, depth, out refusal)) { return true; }
            if (message.Cards is not null && ValidateChildren(message.Cards, depth, "message", out refusal)) { return true; }
        }
        refusal = null;
        return false;
    }
}
