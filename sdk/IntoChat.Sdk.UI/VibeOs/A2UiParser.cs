using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace IntoChat.UI.VibeOs;

public sealed record A2UiDocument(
    string Title,
    View View,
    IReadOnlyList<string> DeclaredPermissions,
    IReadOnlyList<string> ParseErrors,
    IReadOnlyList<string> DeadButtonKeys);

public static class A2UiParser
{
    private const string RootTag = "a2ui";

    public static A2UiDocument Parse(string markup, string fallbackTitle = "Vibe App")
    {
        var errors = new List<string>();
        var deadButtons = new List<string>();
        if (string.IsNullOrWhiteSpace(markup)) { errors.Add("A2UI markup is empty."); return Empty(fallbackTitle, errors, deadButtons); }
        var snippet = ExtractA2UiBlock(markup);
        if (snippet is null) { errors.Add("Missing <a2ui> root element."); return Empty(fallbackTitle, errors, deadButtons); }

        XDocument doc;
        try { doc = XDocument.Parse(snippet, LoadOptions.None); }
        catch (XmlException ex) { errors.Add($"Malformed <a2ui> XML: {ex.Message}"); return Empty(fallbackTitle, errors, deadButtons); }

        var root = doc.Root;
        if (root is null || !root.Name.LocalName.Equals(RootTag, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("Root element must be <a2ui>.");
            return Empty(fallbackTitle, errors, deadButtons);
        }

        var title = Attr(root, "title") is { Length: > 0 } t ? t : fallbackTitle;
        var permissions = ParsePermissions(Attr(root, "permissions"));
        var children = ParseChildren(root, errors, deadButtons);
        var rootNode = children.Count == 1 ? children[0] : new Column(children);
        return new A2UiDocument(title, new View(title, rootNode), permissions, errors, deadButtons);
    }

    private static string? ExtractA2UiBlock(string markup)
    {
        var start = markup.IndexOf("<a2ui", StringComparison.OrdinalIgnoreCase);
        if (start < 0) { return null; }
        const string endTag = "</a2ui>";
        var end = markup.IndexOf(endTag, start, StringComparison.OrdinalIgnoreCase);
        if (end >= 0) { return markup[start..(end + endTag.Length)]; }
        var selfClose = markup.IndexOf("/>", start, StringComparison.Ordinal);
        return selfClose >= 0 ? markup[start..(selfClose + 2)] : markup[start..];
    }

    private static List<string> ParsePermissions(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return []; }
        var list = new List<string>();
        foreach (var part in raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!list.Contains(part, StringComparer.OrdinalIgnoreCase)) { list.Add(part); }
        }
        return list;
    }

    private static List<Node> ParseChildren(XElement parent, List<string> errors, List<string> deadButtons)
    {
        var nodes = new List<Node>();
        foreach (var element in parent.Elements())
        {
            if (ParseNode(element, errors, deadButtons) is { } node) { nodes.Add(node); }
        }
        return nodes;
    }

    private static Node? ParseNode(XElement el, List<string> errors, List<string> deadButtons)
    {
        var tag = el.Name.LocalName.ToLowerInvariant();
        return tag switch
        {
            "column" or "vstack" => new Column(ParseChildren(el, errors, deadButtons))
            {
                Gap = ParseDouble(Attr(el, "gap"), 12),
                Padding = ParseDouble(Attr(el, "padding"), 0),
            },
            "row" or "hstack" => new Row(ParseChildren(el, errors, deadButtons))
            {
                Gap = ParseDouble(Attr(el, "gap"), 12),
                Padding = ParseDouble(Attr(el, "padding"), 0),
            },
            "grid" => new Grid(
                Math.Max(1, ParseInt(Attr(el, "columns"), 2)),
                ParseChildren(el, errors, deadButtons),
                ParseDouble(Attr(el, "gap"), 12)),
            "card" => new Card(
                Attr(el, "title") ?? string.Empty,
                Attr(el, "body") ?? string.Empty,
                ParseChildren(el, errors, deadButtons)),
            "heading" => new Heading(
                Attr(el, "value") ?? el.Value.Trim(),
                Math.Clamp(ParseInt(Attr(el, "level"), 2), 1, 6),
                Attr(el, "subtitle")),
            "text" => new Text(Attr(el, "value") ?? el.Value.Trim())
            {
                Tone = Attr(el, "tone") ?? "neutral",
                Mono = ParseBool(Attr(el, "mono")),
                Tabular = ParseBool(Attr(el, "tabular")),
            },
            "markdown" => new Markdown(Attr(el, "value") ?? el.Value.Trim()),
            "badge" => new Badge(Attr(el, "label") ?? el.Value.Trim(), Attr(el, "tone") ?? "neutral", Attr(el, "icon")),
            "stat" => new StatCardNode(
                Attr(el, "key") ?? Attr(el, "label") ?? "stat",
                Attr(el, "label") ?? string.Empty,
                Attr(el, "value") ?? string.Empty,
                Attr(el, "delta")),
            "progress" => new Progress(
                Attr(el, "label") ?? string.Empty,
                Math.Clamp(ParseDouble(Attr(el, "value"), 0), 0, 1),
                Attr(el, "detail")),
            "divider" => new Divider(Attr(el, "label")),
            "spacer" => new Spacer(ParseDouble(Attr(el, "size"), 12)),
            "info" => new InfoBar(
                Attr(el, "title") ?? string.Empty,
                Attr(el, "message") ?? el.Value.Trim(),
                Attr(el, "tone") ?? "neutral"),
            "action-row" => new ActionRowNode(ParseChildren(el, errors, deadButtons)),
            "field" => ParseField(el),
            "button" => ParseButton(el, deadButtons),
            _ => UnknownTag(tag, errors),
        };
    }

    private static Field ParseField(XElement el)
    {
        var key = Attr(el, "key") ?? Attr(el, "name") ?? "field";
        var name = Attr(el, "name") ?? key;
        var kind = Enum.TryParse<FieldKind>(Attr(el, "kind"), ignoreCase: true, out var parsed) ? parsed : FieldKind.Text;
        var action = Attr(el, "action");
        var target = Attr(el, "target") ?? ".";
        var command = string.IsNullOrWhiteSpace(action) ? null : new Command(target, action.Trim());
        return new Field(key, name, kind, Attr(el, "placeholder"), command)
        {
            Label = Attr(el, "label"),
            Value = Attr(el, "value"),
        };
    }

    private static Node? ParseButton(XElement el, List<string> deadButtons)
    {
        var label = Attr(el, "label") ?? el.Value.Trim();
        var key = Attr(el, "key") ?? (string.IsNullOrWhiteSpace(label) ? "button" : label.ToLowerInvariant().Replace(' ', '-'));
        var action = Attr(el, "action");
        var intentRaw = Attr(el, "intent");
        var tone = Attr(el, "tone") ?? ButtonTone.Neutral;

        if (!string.IsNullOrWhiteSpace(intentRaw) && Enum.TryParse<IntentKind>(intentRaw, ignoreCase: true, out var intentKind))
        {
            return new Button(key, label, Intent: new Intent(intentKind, Attr(el, "arg")), Tone: tone);
        }

        if (string.IsNullOrWhiteSpace(action))
        {
            deadButtons.Add(key);
            return null;
        }

        var target = Attr(el, "target") ?? ".";
        JsonElement? args = null;
        if (Attr(el, "args") is { Length: > 0 } rawArgs)
        {
            using var doc = JsonDocument.Parse(rawArgs);
            args = doc.RootElement.Clone();
        }

        return new Button(key, label, Command: new Command(target, action.Trim(), args), Tone: tone);
    }

    private static Node? UnknownTag(string tag, List<string> errors)
    {
        errors.Add($"Unsupported <a2ui> element '<{tag}>'.");
        return null;
    }

    private static A2UiDocument Empty(string title, List<string> errors, List<string> deadButtons)
        => new(title, new View(title, new Column([])), [], errors, deadButtons);

    private static string? Attr(XElement el, string name)
        => el.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

    private static int ParseInt(string? raw, int fallback)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private static double ParseDouble(string? raw, double fallback)
        => double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private static bool ParseBool(string? raw)
        => bool.TryParse(raw, out var value) && value;
}
