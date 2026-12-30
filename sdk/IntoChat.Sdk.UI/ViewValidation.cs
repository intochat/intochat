using IntoChat.Sdk.UI.Screens;
using System.Text;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.UI;

namespace IntoChat.Sdk.UI;

public static class ViewValidation
{
    private static readonly JsonDocumentOptions Document = new() { MaxDepth = 256 };
    private const string SelfTarget = ".";

    public static bool ToSelf(Command command) => string.Equals(command.Target, SelfTarget, StringComparison.Ordinal);

    public static bool TryNormalizeChildPath(string? rawPath, out string cleanPath)
    {
        cleanPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath)) { return false; }
        var trimmed = rawPath.Trim().Trim('/');
        if (trimmed.Length == 0 || trimmed.Contains('\\', StringComparison.Ordinal) || trimmed.Contains("..", StringComparison.Ordinal)) { return false; }
        foreach (var segment in trimmed.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or ".." || !IsSafeSegment(segment)) { return false; }
        }
        cleanPath = trimmed;
        return true;
    }

    private static bool IsActionProp(string name)
        => name is "command" or "close" or "onClose" or "onDismiss" or "onSubmit" or "onToggle" or "onSelect"
            or "onChange" or "onSave" or "onSearch" or "onPlay" or "onRename" or "onClearAll" or "select"
            or "onApprove" or "onReject" or "onAction" or "onMarkRead" or "onMarkAllRead" or "onExpand"
            or "onOpenFull" or "onSortColumn" or "onAdd" or "onInstantBridge" or "onImportOfflinePack"
            or "onInstall" or "onPause" or "onResume" or "onCancel" or "onSelectModel" or "onManageProviders"
            or "onStop" or "onAttach" or "onVoice" or "onDismissPopover" or "onTrailingAction"
            or "onOpenLightbox" or "onOpenInFilmCraft" or "onMenu" or "onSelectItem" or "onQueryChanged" or "onExecute";

    public static bool TryFindEmojiTofu(string? text, out Rune offending)
    {
        if (!string.IsNullOrEmpty(text))
        {
            foreach (var rune in text.EnumerateRunes())
            {
                if ((rune.Value >= 0x2600 && rune.Value <= 0x27BF)
                    || rune.Value == 0xFE0F
                    || (rune.Value >= 0x1F000 && rune.Value <= 0x1FAFF))
                {
                    offending = rune;
                    return true;
                }
            }
        }

        offending = default;
        return false;
    }

    public static void ValidateNoEmojiTofu(JsonElement element)
    {
        var pending = new Stack<JsonElement>([element]);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            switch (current.ValueKind)
            {
                case JsonValueKind.String:
                    if (TryFindEmojiTofu(current.GetString(), out var offending))
                    {
                        throw new ArgumentException(
                            $"View contains raw Unicode emoji U+{offending.Value:X4} ('{offending}'). Use a Lucide vector icon name or BrandIcon instead of emoji.");
                    }
                    break;
                case JsonValueKind.Object:
                    var kind = Text(current, "kind");
                    var key = Text(current, "key");
                    var role = Text(current, "role");
                    foreach (var property in current.EnumerateObject())
                    {
                        if (IsExemptFromEmojiTofuCheck(kind, key, role, property.Name)) { continue; }
                        pending.Push(property.Value);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in current.EnumerateArray())
                    {
                        pending.Push(item);
                    }
                    break;
            }
        }
    }

    private static bool IsExemptFromEmojiTofuCheck(string? kind, string? key, string? role, string propertyName)
        => propertyName is "args" or "svgMarkup" or "intent" or "actionIntent" or "key"
            || (kind == "chatBubble" && propertyName is "text" or "copyText")
            || (kind == "turnActivity" && propertyName is "thinkingText" or "steps")
            || (kind == "markdown" && propertyName == "value")
            || (kind == "codeBlock" && propertyName == "code")
            || (kind is "textBox" or "textArea" or "searchBox" && propertyName == "value")
            || (kind is "fileEntryRow" or "fileGridCard" && propertyName is "name" or "sourceBadge")
            || (kind == "breadcrumbBar" && propertyName == "segments")
            || (kind == "treeView" && propertyName is "items" or "nodes")
            || (kind == "propertyGrid" && propertyName is "rows" or "items" or "entries")
            || (kind == "text" && string.Equals(role, "user-data", StringComparison.Ordinal) && propertyName == "value")
            || (kind == "listItem" && propertyName == "title" && key is not null && key.StartsWith("thread:", StringComparison.Ordinal))
            || (kind == "headerBar" && propertyName == "title" && string.Equals(key, "header:chat", StringComparison.Ordinal));

    public static bool HasChildren(JsonElement root)
    {
        var pending = new Stack<JsonElement>([root]);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (Text(element, "screen") is not null || Text(element, "neuron") is not null || Text(element, "view") is not null)
                {
                    return true;
                }
                foreach (var property in element.EnumerateObject().Where(p => !IsActionProp(p.Name) && p.Name != "args")) { pending.Push(property.Value); }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray()) { pending.Push(item); }
            }
        }
        return false;
    }

    public static bool TryFindChild(JsonElement root, string cleanPath, string fullChildKey, out string? childRef)
    {
        childRef = null;
        if ((Find(root, cleanPath) ?? Find(root, fullChildKey)) is not { } node) { return false; }
        childRef = Text(node, "screen") ?? Text(node, "neuron") ?? Text(node, "view");
        return true;
    }

    private static bool IsSafeSegment(string segment)
        => segment.All(static ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' or ':');

    public static string Serialize(View view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var json = Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(view, typeof(View)));
        if (Encoding.UTF8.GetByteCount(json) > 1_048_576) { throw new ArgumentException("A view is limited to 1 MiB."); }
        using var document = JsonDocument.Parse(json, Document);
        var count = 0;
        Walk(document.RootElement, 0, ref count);
        ValidateNoEmojiTofu(document.RootElement);
        return json;
    }

    public static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json, Document);
        return document.RootElement.Clone();
    }

    public static JsonElement? Find(JsonElement root, string key)
    {
        var pending = new Stack<JsonElement>([root]);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (IsMatchedKeyNode(element, key)) { return element; }
                foreach (var property in element.EnumerateObject().Reverse().Where(p => !IsActionProp(p.Name) && p.Name != "args")) { pending.Push(property.Value); }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray().Reverse()) { pending.Push(item); }
            }
        }
        return null;
    }

    public static bool SendsToSelf(JsonElement root, string signal)
    {
        var pending = new Stack<JsonElement>([root]);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    if (IsActionProp(property.Name) && property.Value.ValueKind == JsonValueKind.Object
                        && Text(property.Value, "target") == SelfTarget && Text(property.Value, "signal") == signal)
                    {
                        return true;
                    }
                    if (property.Name is not "args") { pending.Push(property.Value); }
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray()) { pending.Push(item); }
            }
        }
        return false;
    }

    private static void Walk(JsonElement element, int depth, ref int count)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String)
            {
                if (++depth > 32 || ++count > 512) { throw new ArgumentException("A view is a tree of at most 512 nodes and depth 32."); }
            }
            foreach (var property in element.EnumerateObject().Where(p => !IsActionProp(p.Name) && p.Name != "args")) { Walk(property.Value, depth, ref count); }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) { Walk(item, depth, ref count); }
        }
    }

    private static bool IsMatchedKeyNode(JsonElement element, string key)
        => (element.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() == key
            && (Has(element, "kind", JsonValueKind.String) || Has(element, "command", JsonValueKind.Object)
                || Has(element, "close", JsonValueKind.Object) || Has(element, "onClose", JsonValueKind.Object)
                || Has(element, "onDismiss", JsonValueKind.Object) || Has(element, "intent", JsonValueKind.Object)
                || Has(element, "resolve", JsonValueKind.Object) || Has(element, "onSubmit", JsonValueKind.Object)
                || Has(element, "onToggle", JsonValueKind.Object) || Has(element, "onSelect", JsonValueKind.Object)
                || Has(element, "onChange", JsonValueKind.Object) || Has(element, "onSave", JsonValueKind.Object)
                || Has(element, "onSearch", JsonValueKind.Object) || Has(element, "onPlay", JsonValueKind.Object)
                || Has(element, "onRename", JsonValueKind.Object) || Has(element, "onClearAll", JsonValueKind.Object)
                || Has(element, "select", JsonValueKind.Object) || Has(element, "onApprove", JsonValueKind.Object)
                || Has(element, "onReject", JsonValueKind.Object) || Has(element, "onAction", JsonValueKind.Object)
                || Has(element, "onMarkRead", JsonValueKind.Object) || Has(element, "onMarkAllRead", JsonValueKind.Object)
                || Has(element, "onExpand", JsonValueKind.Object) || Has(element, "onOpenFull", JsonValueKind.Object)
                || Has(element, "onSortColumn", JsonValueKind.Object) || Has(element, "onAdd", JsonValueKind.Object)
                || Has(element, "onInstantBridge", JsonValueKind.Object) || Has(element, "onImportOfflinePack", JsonValueKind.Object)
                || Has(element, "onSelectModel", JsonValueKind.Object) || Has(element, "onTrailingAction", JsonValueKind.Object)
                || Has(element, "onMenu", JsonValueKind.Object) || Has(element, "onSelectItem", JsonValueKind.Object)
                || Has(element, "onQueryChanged", JsonValueKind.Object) || Has(element, "onExecute", JsonValueKind.Object)))
            || (element.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                && (id.GetString() == key || $"nav:{id.GetString()}" == key)
                && (Has(element, "onSelect", JsonValueKind.Object) || Has(element, "command", JsonValueKind.Object)))
            || (element.TryGetProperty("searchKey", out var sk) && sk.ValueKind == JsonValueKind.String && sk.GetString() == key
                && Has(element, "onSearch", JsonValueKind.Object));

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Has(JsonElement element, string name, JsonValueKind kind) => element.TryGetProperty(name, out var value) && value.ValueKind == kind;
}
