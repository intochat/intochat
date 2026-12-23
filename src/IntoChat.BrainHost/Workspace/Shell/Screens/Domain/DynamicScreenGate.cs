using System.Collections.Frozen;
using IntoChat.UI;

namespace IntoChat.Modules.Flutter.Screens;

public static class DynamicScreenGate
{
    private static readonly string[] RuntimeAllowedComponentPrefixes = ["Control/", "Data/", "Display/"];

    public static FrozenSet<string> RuntimeAllowedComponents { get; } = new[]
    {
        "Control/Button", "Control/IconButton", "Control/TextField", "Control/CheckBox",
        "Control/ToggleSwitch", "Control/Slider", "Control/ComboBox", "Control/SearchBox",
        "Control/TabStrip", "Control/Expander", "Control/ListBox", "Control/Form",
        "Data/Table", "Data/Chart", "Data/JsonTree", "Data/Kanban", "Data/Tree", "Data/CodeDiff",
        "Display/Text", "Display/Heading", "Display/Badge", "Display/Card", "Display/Divider",
        "Display/Markdown", "Display/CodeBlock", "Display/StatCard", "Display/MetricTile",
        "Display/InfoBar", "Display/Progress", "Display/Image", "Display/TagPill", "Display/KeyCap",
        "Display/Toast", "Display/Lottie", "Display/MasteryBadge",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static bool IsRuntimeComponentAllowed(string? component, IReadOnlySet<string>? allowList = null)
    {
        if (string.IsNullOrWhiteSpace(component)) { return false; }
        var trimmed = component.Trim();
        return RuntimeAllowedComponentPrefixes.Any(prefix => trimmed.StartsWith(prefix, StringComparison.Ordinal))
            && (allowList ?? RuntimeAllowedComponents).Contains(trimmed);
    }

    private static readonly string[] ForbiddenTargetTokens =
    [
        "pin-vault", "pin_vault", "pinvault",
        "[internal]", "[persononly]", "person-only", "person_only",
        "confirmations_decide", "confirmations.decide",
        "internal.", "kernel.internal", "system.internal",
    ];

    public static string[] Validate(
        ComposedViewSpec? spec,
        IReadOnlySet<string>? componentAllowList = null,
        Func<ActionBinding, bool>? accessGateCheck = null)
    {
        if (spec is null) { return ["ComposedViewSpec must not be null."]; }

        var violations = new List<string>();
        if (string.IsNullOrWhiteSpace(spec.ScreenId)) { violations.Add("ScreenId must not be empty."); }
        if (string.IsNullOrWhiteSpace(spec.Title)) { violations.Add("Title must not be empty."); }
        if (!string.IsNullOrWhiteSpace(spec.SurfaceToken) && !SemanticTokens.IsValid(spec.SurfaceToken))
        {
            violations.Add($"SurfaceToken '{spec.SurfaceToken}' is not a valid IcSemantic token.");
        }

        var actionMap = ValidateActions(spec.Actions ?? [], accessGateCheck, violations);
        var nodes = spec.Nodes ?? [];
        if (nodes.Length == 0) { violations.Add("ComposedViewSpec must contain at least one node."); }

        ValidateNodes(nodes, new HashSet<string>(StringComparer.Ordinal), actionMap, componentAllowList, violations);
        return [.. violations];
    }

    private static Dictionary<string, ActionBinding> ValidateActions(
        ActionBinding[] actions, Func<ActionBinding, bool>? accessGateCheck, List<string> violations)
    {
        var actionMap = new Dictionary<string, ActionBinding>(StringComparer.Ordinal);
        foreach (var binding in actions)
        {
            if (binding is null) { violations.Add("ActionBinding entry must not be null."); continue; }
            if (string.IsNullOrWhiteSpace(binding.ActionKey)) { violations.Add("ActionBinding.ActionKey must not be empty."); continue; }
            if (!actionMap.TryAdd(binding.ActionKey, binding)) { violations.Add($"Duplicate ActionBinding.ActionKey '{binding.ActionKey}'."); }
            if (string.IsNullOrWhiteSpace(binding.TargetContract)) { violations.Add($"ActionBinding '{binding.ActionKey}' must specify a TargetContract."); }
            if (string.IsNullOrWhiteSpace(binding.Operation)) { violations.Add($"ActionBinding '{binding.ActionKey}' must specify an Operation."); }
            if (!binding.Consented) { violations.Add($"ActionBinding '{binding.ActionKey}' targets unconsented contract '{binding.TargetContract}'."); }
            if (IsForbiddenTarget(binding.TargetContract) || IsForbiddenTarget(binding.Operation))
            {
                violations.Add($"ActionBinding '{binding.ActionKey}' targets forbidden surface '{binding.TargetContract}.{binding.Operation}'.");
            }
            if (accessGateCheck is not null && !accessGateCheck(binding))
            {
                violations.Add($"ActionBinding '{binding.ActionKey}' was denied by AccessGate for '{binding.TargetContract}.{binding.Operation}'.");
            }
        }
        return actionMap;
    }

    private static void ValidateNodes(
        ComposedNodeSpec[] nodes, HashSet<string> seenKeys, Dictionary<string, ActionBinding> actionMap,
        IReadOnlySet<string>? componentAllowList, List<string> violations)
    {
        foreach (var node in nodes)
        {
            if (node is null) { violations.Add("ComposedNodeSpec entry must not be null."); continue; }
            ValidateSingleNode(node, seenKeys, actionMap, componentAllowList, violations);
            if (node.Children is { Length: > 0 }) { ValidateNodes(node.Children, seenKeys, actionMap, componentAllowList, violations); }
        }
    }

    private static void ValidateSingleNode(
        ComposedNodeSpec node, HashSet<string> seenKeys, Dictionary<string, ActionBinding> actionMap,
        IReadOnlySet<string>? componentAllowList, List<string> violations)
    {
        if (string.IsNullOrWhiteSpace(node.Key)) { violations.Add("ComposedNodeSpec.Key must not be empty."); }
        else if (!seenKeys.Add(node.Key)) { violations.Add($"Duplicate node key '{node.Key}'."); }

        if (!IsRuntimeComponentAllowed(node.Component, componentAllowList))
        {
            violations.Add($"Node '{node.Key}' uses disallowed component '{node.Component}'. Only Control/*, Data/*, and Display/* catalog components are permitted.");
        }
        if (!string.IsNullOrWhiteSpace(node.SemanticToken) && !SemanticTokens.IsValid(node.SemanticToken))
        {
            violations.Add($"Node '{node.Key}' uses invalid IcSemantic token '{node.SemanticToken}'.");
        }

        var isInteractive = !string.IsNullOrWhiteSpace(node.Component) && node.Component.StartsWith("Control/", StringComparison.Ordinal);
        if (isInteractive && string.IsNullOrWhiteSpace(node.ActionKey))
        {
            violations.Add($"Interactive node '{node.Key}' ({node.Component}) has no ActionKey (dead button rejected).");
        }
        else if (!string.IsNullOrWhiteSpace(node.ActionKey) && !actionMap.ContainsKey(node.ActionKey))
        {
            var label = isInteractive ? "Interactive node" : "Node";
            violations.Add($"{label} '{node.Key}' references unknown ActionKey '{node.ActionKey}'.");
        }
    }

    private static bool IsForbiddenTarget(string? value)
        => !string.IsNullOrWhiteSpace(value)
            && ForbiddenTargetTokens.Any(forbidden => value.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
}
