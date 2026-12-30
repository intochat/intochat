using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using IntoChat.Sdk.UI;
using Xunit;

namespace IntoChat.Testing;

public sealed class ViewNode
{
    private const int MaxReportedCandidates = 12;

    private static readonly HashSet<string> ActionProperties = new(StringComparer.Ordinal)
    {
        "command",
        "close",
        "onClose",
        "onDismiss",
        "onSubmit",
        "onToggle",
        "onSelect",
        "onChange",
        "onSave",
        "onSearch",
        "onPlay",
        "onRename",
        "onClearAll",
        "select",
        "onApprove",
        "onReject",
        "onAction",
        "onMarkRead",
        "onMarkAllRead",
        "onExpand",
        "onOpenFull",
        "onSortColumn",
        "onAdd",
        "onInstantBridge",
        "onImportOfflinePack",
        "onInstall",
        "onPause",
        "onResume",
        "onCancel",
        "onSelectModel",
        "onManageProviders",
        "onStop",
        "onAttach",
        "onVoice",
        "onDismissPopover",
        "onTrailingAction",
        "onOpenLightbox",
        "onOpenInFilmCraft",
        "onMenu",
        "onSelectItem",
        "onQueryChanged",
        "onExecute",
        "onHover",
    };

    private static readonly HashSet<string> NonTextProperties = new(StringComparer.Ordinal)
    {
        "kind",
        "key",
        "id",
        "searchKey",
        "target",
        "signal",
        "args",
        "icon",
        "leadingIcon",
        "trailingIcon",
        "variant",
        "tone",
        "size",
        "align",
        "justify",
        "direction",
        "slot",
        "refKind",
        "neuronUri",
        "svgMarkup",
        "asset",
        "lottieAsset",
        "src",
        "loopMarker",
        "activeMascotId",
        "mascotId",
        "mountId",
        "color",
        "accent",
        "role",
        "orientation",
        "placement",
        "intent",
        "actionIntent",
        "href",
        "url",
    };

    private readonly string? _scope;

    internal ViewNode(JsonElement element, string? scope = null)
    {
        Element = element;
        _scope = scope;
    }

    public JsonElement Element { get; }

    public string? Key => GetString("key");

    public string? Id => GetString("id");

    public string? Kind => GetString("kind");

    public string Describe()
    {
        var kind = Kind;
        var key = Key ?? Id;
        if (kind is not null && key is not null)
        {
            return $"{kind}[key='{key}']";
        }

        if (key is not null)
        {
            return $"node[key='{key}']";
        }

        if (kind is not null)
        {
            return !string.IsNullOrWhiteSpace(_scope) ? $"{kind} ({_scope})" : kind;
        }

        return !string.IsNullOrWhiteSpace(_scope) ? _scope : Element.ValueKind.ToString();
    }

    public ViewNode? TryFind(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var found = ViewValidation.Find(Element, key);
        return found is { } element ? new ViewNode(element) : null;
    }

    public ViewNode Find(string key)
    {
        var found = TryFind(key);
        if (found is not null)
        {
            return found;
        }

        var available = CollectKeys();
        var suffix = available.Count == 0
            ? " No keyed nodes exist in this subtree."
            : $" Available keys ({available.Count}): {FormatSample(available)}.";
        Fail($"Expected node with key '{key}' in {Describe()}, but it was not found.{suffix}");
        return null!;
    }

    public ViewNode AssertHasKey(string key) => Find(key);

    public ViewNode AssertNoKey(string key)
    {
        var found = TryFind(key);
        if (found is not null)
        {
            Fail($"Expected no node with key '{key}' in {Describe()}, but found {found.Describe()}.");
        }

        return this;
    }

    public IReadOnlyList<ViewNode> FindByKind(string kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        var matches = new List<ViewNode>();
        foreach (var node in EnumerateSubtreeNodes())
        {
            if (string.Equals(node.Kind, kind, StringComparison.Ordinal))
            {
                matches.Add(node);
            }
        }

        return matches;
    }

    public ViewNode AssertHasKind(string kind)
    {
        var matches = FindByKind(kind);
        if (matches.Count > 0)
        {
            return matches[0];
        }

        var kinds = CollectKinds();
        var suffix = kinds.Count == 0
            ? " No typed nodes exist in this subtree."
            : $" Available kinds: {FormatSample(kinds)}.";
        Fail($"Expected at least one node of kind '{kind}' in {Describe()}, but found none.{suffix}");
        return null!;
    }

    public ViewNode SingleByKind(string kind)
    {
        var matches = FindByKind(kind);
        if (matches.Count == 1)
        {
            return matches[0];
        }

        if (matches.Count == 0)
        {
            var kinds = CollectKinds();
            var suffix = kinds.Count == 0 ? string.Empty : $" Available kinds: {FormatSample(kinds)}.";
            Fail($"Expected exactly 1 node of kind '{kind}' in {Describe()}, but found 0.{suffix}");
        }

        Fail($"Expected exactly 1 node of kind '{kind}' in {Describe()}, but found {matches.Count} ({FormatSample(matches.Select(static n => n.Describe()).ToList())}).");
        return null!;
    }

    public ViewNode AssertNoKind(string kind)
    {
        var matches = FindByKind(kind);
        if (matches.Count > 0)
        {
            Fail($"Expected no nodes of kind '{kind}' in {Describe()}, but found {matches.Count} ({FormatSample(matches.Select(static n => n.Describe()).ToList())}).");
        }

        return this;
    }

    public IReadOnlyList<ViewNode> Descendants()
    {
        var list = EnumerateSubtreeNodes();
        if (list.Count > 0)
        {
            list.RemoveAt(0);
        }

        return list;
    }

    public IReadOnlyList<ViewNode> FindAll(Func<ViewNode, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var matches = new List<ViewNode>();
        foreach (var node in EnumerateSubtreeNodes())
        {
            if (predicate(node))
            {
                matches.Add(node);
            }
        }

        return matches;
    }

    public ViewNode? TryFind(Func<ViewNode, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        foreach (var node in EnumerateSubtreeNodes())
        {
            if (predicate(node))
            {
                return node;
            }
        }

        return null;
    }

    public ViewNode Find(Func<ViewNode, bool> predicate, string description)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        var found = TryFind(predicate);
        if (found is not null)
        {
            return found;
        }

        Fail($"Expected node matching {description} in {Describe()}, but none was found.");
        return null!;
    }

    public bool HasCommandSignal(string signal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        return TryFindBySignal(signal) is not null;
    }

    public ViewNode? TryFindBySignal(string signal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        foreach (var node in EnumerateSubtreeNodes())
        {
            if (NodeHasSignal(node.Element, signal))
            {
                return node;
            }
        }

        return null;
    }

    public ViewNode FindBySignal(string signal)
    {
        var found = TryFindBySignal(signal);
        if (found is not null)
        {
            return found;
        }

        var signals = CollectSignals();
        var suffix = signals.Count == 0
            ? " No command signals exist in this subtree."
            : $" Available signals: {FormatSample(signals)}.";
        Fail($"Expected a node emitting signal '{signal}' in {Describe()}, but none was found.{suffix}");
        return null!;
    }

    public ViewNode AssertHasCommandSignal(string signal) => FindBySignal(signal);

    public bool HasProperty(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Element.ValueKind == JsonValueKind.Object && Element.TryGetProperty(name, out _);
    }

    public JsonElement? GetProperty(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Element.ValueKind == JsonValueKind.Object && Element.TryGetProperty(name, out var value)
            ? value
            : null;
    }

    public string? GetString(string name)
        => GetProperty(name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    public bool? GetBool(string name)
        => GetProperty(name) is { ValueKind: JsonValueKind.True or JsonValueKind.False } value ? value.GetBoolean() : null;

    public int? GetInt32(string name)
        => GetProperty(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var n) ? n : null;

    public long? GetInt64(string name)
        => GetProperty(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var n) ? n : null;

    public double? GetDouble(string name)
        => GetProperty(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var n) ? n : null;

    public decimal? GetDecimal(string name)
        => GetProperty(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDecimal(out var n) ? n : null;

    public ViewNode AssertKind(string expectedKind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedKind);
        var actual = Kind;
        if (!string.Equals(actual, expectedKind, StringComparison.Ordinal))
        {
            Fail($"Expected {Describe()} to have kind '{expectedKind}', but actual kind was '{actual ?? "<missing>"}'.");
        }

        return this;
    }

    public ViewNode AssertString(string propertyName, string expected, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        ArgumentNullException.ThrowIfNull(expected);
        var prop = RequireProperty(propertyName, JsonValueKind.String);
        var actual = prop.GetString()!;
        if (!string.Equals(actual, expected, comparison))
        {
            Fail($"Expected property '{propertyName}' on {Describe()} to equal '{expected}', but actual was '{actual}'.");
        }

        return this;
    }

    public ViewNode AssertStringContains(string propertyName, string expectedSubstring, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        ArgumentNullException.ThrowIfNull(expectedSubstring);
        var prop = RequireProperty(propertyName, JsonValueKind.String);
        var actual = prop.GetString()!;
        if (!actual.Contains(expectedSubstring, comparison))
        {
            Fail($"Expected property '{propertyName}' on {Describe()} to contain '{expectedSubstring}', but actual was '{actual}'.");
        }

        return this;
    }

    public ViewNode AssertBool(string propertyName, bool expected)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        var prop = RequireProperty(propertyName, JsonValueKind.True, JsonValueKind.False);
        var actual = prop.GetBoolean();
        if (actual != expected)
        {
            Fail($"Expected boolean property '{propertyName}' on {Describe()} to be {expected}, but actual was {actual}.");
        }

        return this;
    }

    public ViewNode AssertInt32(string propertyName, int expected)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        var prop = RequireProperty(propertyName, JsonValueKind.Number);
        if (!prop.TryGetInt32(out var actual))
        {
            Fail($"Expected Int32 property '{propertyName}' on {Describe()} to be {expected}, but raw value '{prop.GetRawText()}' is not an Int32.");
        }

        if (actual != expected)
        {
            Fail($"Expected Int32 property '{propertyName}' on {Describe()} to be {expected}, but actual was {actual}.");
        }

        return this;
    }

    public ViewNode AssertInt64(string propertyName, long expected)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        var prop = RequireProperty(propertyName, JsonValueKind.Number);
        if (!prop.TryGetInt64(out var actual))
        {
            Fail($"Expected Int64 property '{propertyName}' on {Describe()} to be {expected}, but raw value '{prop.GetRawText()}' is not an Int64.");
        }

        if (actual != expected)
        {
            Fail($"Expected Int64 property '{propertyName}' on {Describe()} to be {expected}, but actual was {actual}.");
        }

        return this;
    }

    public ViewNode AssertDouble(string propertyName, double expected, double tolerance = 1e-6)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        var prop = RequireProperty(propertyName, JsonValueKind.Number);
        if (!prop.TryGetDouble(out var actual))
        {
            Fail($"Expected Double property '{propertyName}' on {Describe()} to be {expected.ToString(CultureInfo.InvariantCulture)}, but raw value '{prop.GetRawText()}' is not a Double.");
        }

        if (Math.Abs(actual - expected) > tolerance)
        {
            Fail($"Expected Double property '{propertyName}' on {Describe()} to be {expected.ToString(CultureInfo.InvariantCulture)} (±{tolerance.ToString(CultureInfo.InvariantCulture)}), but actual was {actual.ToString(CultureInfo.InvariantCulture)}.");
        }

        return this;
    }

    public ViewNode AssertDecimal(string propertyName, decimal expected)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        var prop = RequireProperty(propertyName, JsonValueKind.Number);
        if (!prop.TryGetDecimal(out var actual))
        {
            Fail($"Expected Decimal property '{propertyName}' on {Describe()} to be {expected.ToString(CultureInfo.InvariantCulture)}, but raw value '{prop.GetRawText()}' is not a Decimal.");
        }

        if (actual != expected)
        {
            Fail($"Expected Decimal property '{propertyName}' on {Describe()} to be {expected.ToString(CultureInfo.InvariantCulture)}, but actual was {actual.ToString(CultureInfo.InvariantCulture)}.");
        }

        return this;
    }

    public IReadOnlyList<string> CollectText()
    {
        var texts = new List<string>();
        CollectTextRecursive(Element, texts);
        return texts;
    }

    public bool ContainsText(string expected, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(expected);
        foreach (var text in CollectText())
        {
            if (text.Contains(expected, comparison))
            {
                return true;
            }
        }

        return false;
    }

    public ViewNode AssertContainsText(string expected, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (ContainsText(expected, comparison))
        {
            return this;
        }

        var texts = CollectText();
        var suffix = texts.Count == 0
            ? " No visible text values were found in this subtree."
            : $" Sample text values ({texts.Count} total): {FormatSample(texts)}.";
        Fail($"Expected text '{expected}' in {Describe()}, but it was not found.{suffix}");
        return this;
    }

    public ViewNode AssertDoesNotContainText(string unexpected, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(unexpected);
        foreach (var text in CollectText())
        {
            if (text.Contains(unexpected, comparison))
            {
                Fail($"Expected {Describe()} not to contain text '{unexpected}', but found matching value '{Truncate(text, 120)}'.");
            }
        }

        return this;
    }

    public bool ContainsStringValue(string expected, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(expected);
        var pending = new Stack<JsonElement>([Element]);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            switch (current.ValueKind)
            {
                case JsonValueKind.String:
                    if (current.GetString()?.Contains(expected, comparison) == true)
                    {
                        return true;
                    }

                    break;
                case JsonValueKind.Object:
                    foreach (var prop in current.EnumerateObject())
                    {
                        pending.Push(prop.Value);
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

        return false;
    }

    public ViewNode AssertContainsStringValue(string expected, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (!ContainsStringValue(expected, comparison))
        {
            Fail($"Expected decoded string value containing '{expected}' in {Describe()}, but none was found.");
        }

        return this;
    }

    public ViewNode AssertDoesNotContainStringValue(string unexpected, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(unexpected);
        if (ContainsStringValue(unexpected, comparison))
        {
            Fail($"Expected {Describe()} not to contain decoded string value '{unexpected}', but a matching value was found.");
        }

        return this;
    }

    private JsonElement RequireProperty(string propertyName, params JsonValueKind[] allowedKinds)
    {
        JsonElement value = default;
        if (Element.ValueKind != JsonValueKind.Object || !Element.TryGetProperty(propertyName, out value))
        {
            var available = Element.ValueKind == JsonValueKind.Object
                ? Element.EnumerateObject().Select(static p => p.Name).ToList()
                : [];
            var suffix = available.Count == 0
                ? string.Empty
                : $" Available properties: {FormatSample(available)}.";
            Fail($"Expected property '{propertyName}' on {Describe()}, but the property was missing.{suffix}");
        }

        if (!allowedKinds.Contains(value.ValueKind))
        {
            Fail($"Expected property '{propertyName}' on {Describe()} to have JSON kind {string.Join(" or ", allowedKinds)}, but actual kind was {value.ValueKind}.");
        }

        return value;
    }

    private List<ViewNode> EnumerateSubtreeNodes()
    {
        var nodes = new List<ViewNode>();
        var pending = new Stack<JsonElement>([Element]);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (current.ValueKind == JsonValueKind.Object)
            {
                if (IsUiNode(current))
                {
                    nodes.Add(new ViewNode(current));
                }

                foreach (var prop in current.EnumerateObject().Reverse())
                {
                    if (ActionProperties.Contains(prop.Name) || string.Equals(prop.Name, "args", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    pending.Push(prop.Value);
                }
            }
            else if (current.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in current.EnumerateArray().Reverse())
                {
                    pending.Push(item);
                }
            }
        }

        return nodes;
    }

    private static bool IsUiNode(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (element.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String)
        {
            return true;
        }

        return element.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String;
    }

    private static bool NodeHasSignal(JsonElement element, string signal)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var prop in element.EnumerateObject())
        {
            if (ActionProperties.Contains(prop.Name)
                && prop.Value.ValueKind == JsonValueKind.Object
                && prop.Value.TryGetProperty("signal", out var sig)
                && sig.ValueKind == JsonValueKind.String
                && string.Equals(sig.GetString(), signal, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void CollectTextRecursive(JsonElement element, List<string> texts)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var value = element.GetString();
                if (!string.IsNullOrEmpty(value))
                {
                    texts.Add(value);
                }

                break;
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    if (ActionProperties.Contains(prop.Name) || NonTextProperties.Contains(prop.Name))
                    {
                        continue;
                    }

                    CollectTextRecursive(prop.Value, texts);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectTextRecursive(item, texts);
                }

                break;
        }
    }

    private List<string> CollectKeys()
    {
        var keys = new List<string>();
        foreach (var node in EnumerateSubtreeNodes())
        {
            var key = node.Key ?? node.Id;
            if (!string.IsNullOrWhiteSpace(key))
            {
                keys.Add(key);
            }
        }

        return keys;
    }

    private List<string> CollectKinds()
    {
        var kinds = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in EnumerateSubtreeNodes())
        {
            if (node.Kind is { } kind && seen.Add(kind))
            {
                kinds.Add(kind);
            }
        }

        return kinds;
    }

    private List<string> CollectSignals()
    {
        var signals = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in EnumerateSubtreeNodes())
        {
            foreach (var prop in node.Element.EnumerateObject())
            {
                if (ActionProperties.Contains(prop.Name)
                    && prop.Value.ValueKind == JsonValueKind.Object
                    && prop.Value.TryGetProperty("signal", out var sig)
                    && sig.ValueKind == JsonValueKind.String
                    && sig.GetString() is { } name
                    && seen.Add(name))
                {
                    signals.Add(name);
                }
            }
        }

        return signals;
    }

    private static string FormatSample(IReadOnlyList<string> items)
    {
        var shown = items.Take(MaxReportedCandidates).Select(static s => $"'{Truncate(s, 60)}'");
        var joined = string.Join(", ", shown);
        return items.Count > MaxReportedCandidates
            ? $"{joined}, ... (+{items.Count - MaxReportedCandidates} more)"
            : joined;
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : string.Concat(value.AsSpan(0, maxLength - 3), "...");

    [DoesNotReturn]
    private static void Fail(string message) => Assert.Fail(message);
}
