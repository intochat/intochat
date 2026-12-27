using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IntoChat.Sdk.UI.Synapses;

internal static class ViewNodes
{
    public const string ViewType = "DigitalBrain.UI.View";

    public static JsonElement? Find(JsonElement root, string key)
    {
        var pending = new Stack<JsonElement>([root]);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element.ValueKind == JsonValueKind.Object)
            {
                if ((element.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() == key
                    && (Has(element, "kind", JsonValueKind.String) || CarriesAction(element)))
                    || (element.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                        && (id.GetString() == key || $"nav:{id.GetString()}" == key)
                        && (Has(element, "onSelect", JsonValueKind.Object) || Has(element, "command", JsonValueKind.Object)))
                    || (element.TryGetProperty("searchKey", out var sk) && sk.ValueKind == JsonValueKind.String && sk.GetString() == key
                        && Has(element, "onSearch", JsonValueKind.Object))) { return element; }
                if (IsChildControlRef(element, key)) { return element; }
                foreach (var property in element.EnumerateObject().Reverse().Where(p => p.Name is not ("command" or "close" or "onClose" or "onDismiss" or "onSubmit" or "onToggle" or "onSelect" or "onSelectItem" or "onChange" or "onSave" or "onSearch" or "onPlay" or "onRename" or "onClearAll" or "onStop" or "onAttach" or "onSelectModel" or "onHover" or "select" or "args"))) { pending.Push(property.Value); }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray().Reverse()) { pending.Push(item); }
            }
        }

        return null;
    }

    private static bool IsChildControlRef(JsonElement element, string key)
        => element.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() == "neuronRef"
            && element.TryGetProperty("refKind", out var refKind) && refKind.ValueKind == JsonValueKind.String && refKind.GetString() == "child"
            && element.TryGetProperty("neuronUri", out var uri) && uri.ValueKind == JsonValueKind.String && uri.GetString() is { } raw
            && raw.EndsWith("/" + key, StringComparison.Ordinal);

    private static bool CarriesAction(JsonElement element)
        => Has(element, "command", JsonValueKind.Object)
            || Has(element, "onClose", JsonValueKind.Object)
            || Has(element, "onDismiss", JsonValueKind.Object)
            || Has(element, "onSubmit", JsonValueKind.Object)
            || Has(element, "onToggle", JsonValueKind.Object)
            || Has(element, "onSelect", JsonValueKind.Object)
            || Has(element, "onSelectItem", JsonValueKind.Object)
            || Has(element, "onChange", JsonValueKind.Object)
            || Has(element, "onSave", JsonValueKind.Object)
            || Has(element, "onSearch", JsonValueKind.Object)
            || Has(element, "onPlay", JsonValueKind.Object)
            || Has(element, "onRename", JsonValueKind.Object)
            || Has(element, "onClearAll", JsonValueKind.Object)
            || Has(element, "onStop", JsonValueKind.Object)
            || Has(element, "onAttach", JsonValueKind.Object)
            || Has(element, "onSelectModel", JsonValueKind.Object)
            || Has(element, "onHover", JsonValueKind.Object)
            || Has(element, "select", JsonValueKind.Object)
            || Has(element, "intent", JsonValueKind.Object)
            || Has(element, "resolve", JsonValueKind.Object);

    private static bool Has(JsonElement element, string name, JsonValueKind kind) => element.TryGetProperty(name, out var value) && value.ValueKind == kind;

    public static IntoChat.Sdk.UI.UIWirePrimitives.Command? CommandOf(JsonElement node, string? value = null, string? matchedKey = null)
    {
        var kindStr = node.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String ? kind.GetString() : null;
        if (kindStr == "navigationView")
        {
            if (matchedKey is not null
                && node.TryGetProperty("searchKey", out var sk) && sk.ValueKind == JsonValueKind.String && sk.GetString() == matchedKey
                && TryReadCommand(node, "onSearch", out var searchCmd))
            {
                return searchCmd;
            }
            if (!string.IsNullOrWhiteSpace(value)
                && node.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object
                        && item.TryGetProperty("id", out var itemId) && itemId.ValueKind == JsonValueKind.String
                        && string.Equals(itemId.GetString(), value, StringComparison.OrdinalIgnoreCase)
                        && TryReadCommand(item, "onSelect", out var itemCmd))
                    {
                        return itemCmd;
                    }
                }
            }
            if (TryReadCommand(node, "onSelect", out var navSelectCmd)) { return navSelectCmd; }
            if (TryReadCommand(node, "onSearch", out var navSearchCmd)) { return navSearchCmd; }
            return null;
        }
        var member = kindStr switch
        {
            "textBox" or "passwordBox" or "pinInput" or "textArea" or "chatComposer" => "onSubmit",
            "searchBox" => Has(node, "onSubmit", JsonValueKind.Object) ? "onSubmit" : "onChange",
            "toggle" or "toggleButton" or "checkBox" or "expander" or "filterChipBar" => "onToggle",
            "select" or "tabs" or "listItem" or "coloredTabStrip" or "treeView" or "breadcrumbBar"
                or "buttonGroup" or "menuFlyout" or "fileDropZone" or "radioGroup" or "segmentedControl"
                or "datePicker" or "timePicker" or "colorPicker" => "onSelect",
            "splitButton" => Has(node, "command", JsonValueKind.Object) ? "command" : "onSelectItem",
            "dropDownButton" => "onSelectItem",
            "slider" or "numberBox" or "tagInput" or "rangeSlider" => "onChange",
            "inlineSave" => "onSave",
            "masterDetail" => "onSearch",
            "modalOverlay" or "drawer" => "onClose",
            "popover" => "onDismiss",
            "voiceClipCard" => "onPlay",
            "dataTable" => "select",
            _ => Has(node, "command", JsonValueKind.Object) ? "command"
                : Has(node, "onClose", JsonValueKind.Object) ? "onClose"
                : Has(node, "onDismiss", JsonValueKind.Object) ? "onDismiss"
                : Has(node, "onSubmit", JsonValueKind.Object) ? "onSubmit"
                : Has(node, "onToggle", JsonValueKind.Object) ? "onToggle"
                : Has(node, "onSelect", JsonValueKind.Object) ? "onSelect"
                : Has(node, "onSelectItem", JsonValueKind.Object) ? "onSelectItem"
                : Has(node, "onChange", JsonValueKind.Object) ? "onChange"
                : Has(node, "onSave", JsonValueKind.Object) ? "onSave"
                : Has(node, "onSearch", JsonValueKind.Object) ? "onSearch"
                : Has(node, "onPlay", JsonValueKind.Object) ? "onPlay"
                : Has(node, "onRename", JsonValueKind.Object) ? "onRename"
                : Has(node, "onClearAll", JsonValueKind.Object) ? "onClearAll"
                : "command",
        };
        return TryReadCommand(node, member, out var resolved) ? resolved : null;
    }

    private static bool TryReadCommand(JsonElement element, string member, out IntoChat.Sdk.UI.UIWirePrimitives.Command? resolved)
    {
        resolved = null;
        if (!element.TryGetProperty(member, out var command) || command.ValueKind != JsonValueKind.Object) { return false; }
        if (!command.TryGetProperty("target", out var target) || target.ValueKind != JsonValueKind.String
            || !command.TryGetProperty("signal", out var signal) || signal.ValueKind != JsonValueKind.String) { return false; }
        JsonElement? args = command.TryGetProperty("args", out var a) && a.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? a : null;
        resolved = new IntoChat.Sdk.UI.UIWirePrimitives.Command(target.GetString()!, signal.GetString()!, args);
        return true;
    }

    public const string By = "by";

    private static bool HasBy(JsonElement element)
        => element.ValueKind == JsonValueKind.Object && element.EnumerateObject().Any(p => string.Equals(p.Name, By, StringComparison.OrdinalIgnoreCase));

    public static JsonElement Payload(JsonElement? args, string? fieldValue, string? by)
    {
        if (fieldValue is null && by is null && args is { } only && !HasBy(only)) { return only.Clone(); }
        var payload = args is { ValueKind: JsonValueKind.Object } given ? JsonObject.Create(given) ?? [] : [];
        if (fieldValue is not null) { payload["value"] = fieldValue; }
        List<string>? byKeys = null;
        foreach (var (key, _) in payload)
        {
            if (string.Equals(key, By, StringComparison.OrdinalIgnoreCase))
            {
                byKeys ??= [];
                byKeys.Add(key);
            }
        }
        if (byKeys is not null)
        {
            foreach (var key in byKeys) { _ = payload.Remove(key); }
        }
        if (by is not null) { payload[By] = by; }
        using var doc = JsonDocument.Parse(payload.ToJsonString());
        return doc.RootElement.Clone();
    }

    public static bool DeclaresBy(JsonElement root)
    {
        var pending = new Stack<JsonElement>([root]);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Name is "command" or "close" or "onClose" or "onDismiss" or "onSubmit" or "onToggle" or "onSelect" or "onSelectItem" or "onChange" or "onSave" or "onSearch" or "onPlay" or "onRename" or "onClearAll" or "onStop" or "onAttach" or "onSelectModel" or "onHover" or "select"
                        && property.Value.ValueKind == JsonValueKind.Object
                        && property.Value.TryGetProperty("args", out var args) && HasBy(args)) { return true; }
                    pending.Push(property.Value);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray()) { pending.Push(item); }
            }
        }

        return false;
    }
}
