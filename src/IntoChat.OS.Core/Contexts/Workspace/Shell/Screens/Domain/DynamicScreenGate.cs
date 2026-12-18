using IntoChat.OS.UI;

namespace IntoChat.OS.Modules.Flutter.Screens;

/// <summary>
/// Fail-closed validation gate for <see cref="ComposedViewSpec"/> at publish time.
/// Rejects any spec with disallowed components, invalid <c>IcSemantic</c> tokens, unbound interactive nodes
/// (zero dead buttons), or unconsented / <c>[Internal]</c> / <c>[PersonOnly]</c> / <c>pin-vault</c> targets.
/// </summary>
public static class DynamicScreenGate
{
    private static readonly string[] ForbiddenTargetTokens =
    [
        "pin-vault",
        "pin_vault",
        "pinvault",
        "[internal]",
        "[persononly]",
        "person-only",
        "person_only",
        "confirmations_decide",
        "confirmations.decide",
        "internal.",
        "kernel.internal",
        "system.internal",
    ];

    /// <summary>
    /// Validates <paramref name="spec"/> against the runtime <see cref="DesignComponentCatalog"/> allow-list,
    /// zero-dead-button invariant, and Zero-Trust action binding rules.
    /// </summary>
    public static string[] Validate(
        ComposedViewSpec? spec,
        IReadOnlySet<string>? componentAllowList = null,
        Func<ActionBinding, bool>? accessGateCheck = null)
    {
        if (spec is null)
        {
            return ["ComposedViewSpec must not be null."];
        }

        var violations = new List<string>();

        if (string.IsNullOrWhiteSpace(spec.ScreenId))
        {
            violations.Add("ScreenId must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(spec.Title))
        {
            violations.Add("Title must not be empty.");
        }

        if (!string.IsNullOrWhiteSpace(spec.SurfaceToken) && !DesignComponentCatalog.IsSemanticTokenAllowed(spec.SurfaceToken))
        {
            violations.Add($"SurfaceToken '{spec.SurfaceToken}' is not a valid IcSemantic token.");
        }

        var actions = spec.Actions ?? [];
        var actionMap = new Dictionary<string, ActionBinding>(StringComparer.Ordinal);
        foreach (var binding in actions)
        {
            if (binding is null)
            {
                violations.Add("ActionBinding entry must not be null.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(binding.ActionKey))
            {
                violations.Add("ActionBinding.ActionKey must not be empty.");
                continue;
            }

            if (!actionMap.TryAdd(binding.ActionKey, binding))
            {
                violations.Add($"Duplicate ActionBinding.ActionKey '{binding.ActionKey}'.");
            }

            if (string.IsNullOrWhiteSpace(binding.TargetContract))
            {
                violations.Add($"ActionBinding '{binding.ActionKey}' must specify a TargetContract.");
            }

            if (string.IsNullOrWhiteSpace(binding.Operation))
            {
                violations.Add($"ActionBinding '{binding.ActionKey}' must specify an Operation.");
            }

            if (!binding.Consented)
            {
                violations.Add($"ActionBinding '{binding.ActionKey}' targets unconsented contract '{binding.TargetContract}'.");
            }

            if (IsForbiddenTarget(binding.TargetContract) || IsForbiddenTarget(binding.Operation))
            {
                violations.Add($"ActionBinding '{binding.ActionKey}' targets forbidden surface '{binding.TargetContract}.{binding.Operation}'.");
            }

            if (accessGateCheck is not null && !accessGateCheck(binding))
            {
                violations.Add($"ActionBinding '{binding.ActionKey}' was denied by AccessGate for '{binding.TargetContract}.{binding.Operation}'.");
            }
        }

        var nodes = spec.Nodes ?? [];
        if (nodes.Length == 0)
        {
            violations.Add("ComposedViewSpec must contain at least one node.");
        }

        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        ValidateNodes(nodes, seenKeys, actionMap, componentAllowList, violations);

        return [.. violations];
    }

    private static void ValidateNodes(
        ComposedNodeSpec[] nodes,
        HashSet<string> seenKeys,
        Dictionary<string, ActionBinding> actionMap,
        IReadOnlySet<string>? componentAllowList,
        List<string> violations)
    {
        foreach (var node in nodes)
        {
            if (node is null)
            {
                violations.Add("ComposedNodeSpec entry must not be null.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(node.Key))
            {
                violations.Add("ComposedNodeSpec.Key must not be empty.");
            }
            else if (!seenKeys.Add(node.Key))
            {
                violations.Add($"Duplicate node key '{node.Key}'.");
            }

            if (!DesignComponentCatalog.IsRuntimeComponentAllowed(node.Component, componentAllowList))
            {
                violations.Add($"Node '{node.Key}' uses disallowed component '{node.Component}'. Only Control/*, Data/*, and Display/* catalog components are permitted.");
            }

            if (!string.IsNullOrWhiteSpace(node.SemanticToken) && !DesignComponentCatalog.IsSemanticTokenAllowed(node.SemanticToken))
            {
                violations.Add($"Node '{node.Key}' uses invalid IcSemantic token '{node.SemanticToken}'.");
            }

            var isInteractive = !string.IsNullOrWhiteSpace(node.Component)
                && node.Component.StartsWith("Control/", StringComparison.Ordinal);

            if (isInteractive)
            {
                if (string.IsNullOrWhiteSpace(node.ActionKey))
                {
                    violations.Add($"Interactive node '{node.Key}' ({node.Component}) has no ActionKey (dead button rejected).");
                }
                else if (!actionMap.ContainsKey(node.ActionKey))
                {
                    violations.Add($"Interactive node '{node.Key}' references unknown ActionKey '{node.ActionKey}'.");
                }
            }
            else if (!string.IsNullOrWhiteSpace(node.ActionKey) && !actionMap.ContainsKey(node.ActionKey))
            {
                violations.Add($"Node '{node.Key}' references unknown ActionKey '{node.ActionKey}'.");
            }

            if (node.Children is { Length: > 0 })
            {
                ValidateNodes(node.Children, seenKeys, actionMap, componentAllowList, violations);
            }
        }
    }

    private static bool IsForbiddenTarget(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        foreach (var forbidden in ForbiddenTargetTokens)
        {
            if (value.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
