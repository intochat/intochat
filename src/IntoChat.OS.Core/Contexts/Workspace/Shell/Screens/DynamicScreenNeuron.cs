/*
# Dynamic Screen
Role: VibeOS
Shipped: true
Operations: compose, act

Runtime-composed VibeOS dynamic screen neuron (`screen.dynamic`). Accepts a `ComposedViewSpec`
validated fail-closed by `DynamicScreenGate` against the runtime `DesignComponentCatalog` allow-list
and explicit consented `[EntityContract]` `ActionBinding` entries.
*/
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Modules.Flutter.Screens;

/// <summary>Persisted state of a <see cref="DynamicScreenNeuron"/>.</summary>
[GenerateSerializer, Alias("ui.dynamic-screen-state")]
public sealed record DynamicScreenState(
    [property: Id(0)] ComposedViewSpec? Spec = null,
    [property: Id(1)] long Generation = 0,
    [property: Id(2)] string? LastActionKey = null,
    [property: Id(3)] string? LastActionStatus = null,
    [property: Id(4)] Dictionary<string, string>? Values = null)
{
    public DynamicScreenState() : this(null, 0, null, null, null) { }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(DynamicScreenState))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(ComposedViewSpec))]
[JsonSerializable(typeof(ComposedNodeSpec))]
[JsonSerializable(typeof(ActionBinding))]
[JsonSerializable(typeof(DynamicScreenComposeResult))]
[JsonSerializable(typeof(DynamicScreenAct))]
public sealed partial class DynamicScreenJsonContext : JsonSerializerContext;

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
        }

        return [.. violations];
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

/// <summary>
/// Runtime-composed VibeOS dynamic screen neuron (<c>screen.dynamic</c>).
/// Accepts a <see cref="ComposedViewSpec"/> validated fail-closed by <see cref="DynamicScreenGate"/>,
/// renders only allow-listed catalog components, and dispatches bound actions through <see cref="DynamicScreenAct"/>.
/// </summary>
[Neuron(IDynamicScreen.TypeName)]
[OwnerSurface]
public sealed partial class DynamicScreenNeuron(ILogger<DynamicScreenNeuron>? logger = null) : Screen<DynamicScreenState>, IDynamicScreen
{
    static DynamicScreenNeuron() => RuntimeProtocol.Register(DynamicScreenJsonContext.Default);

    public async Task<DynamicScreenComposeResult> Compose(ComposedViewSpec spec)
    {
        var violations = DynamicScreenGate.Validate(spec);
        if (violations.Length > 0)
        {
            return new DynamicScreenComposeResult(
                Accepted: false,
                ScreenId: spec?.ScreenId ?? string.Empty,
                Generation: State.Generation,
                Violations: violations,
                View: null);
        }

        var initialValues = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var node in spec.Nodes)
        {
            if (!node.Component.StartsWith("Control/", StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(node.Value))
            {
                initialValues[node.Key] = node.Value;
            }
        }

        var nextGeneration = State.Generation + 1;
        var next = State with
        {
            Spec = spec,
            Generation = nextGeneration,
            LastActionStatus = "composed",
            Values = initialValues,
        };

        await Show(next);
        await TryOpenWorkspaceWindowAsync(spec.ScreenId);
        await TryRecordResonancePatternAsync(spec);
        var published = await Read();
        return new DynamicScreenComposeResult(
            Accepted: true,
            ScreenId: spec.ScreenId,
            Generation: nextGeneration,
            Violations: [],
            View: published);
    }

    [ReadOnlyCall]
    public Task<ComposedViewSpec?> ReadSpec() => Task.FromResult(State.Spec);

    [On]
    public async Task OnAct(DynamicScreenAct act)
    {
        ArgumentNullException.ThrowIfNull(act);
        var spec = State.Spec;
        if (spec is null)
        {
            return;
        }

        var binding = Array.Find(spec.Actions, a => string.Equals(a.ActionKey, act.ActionKey, StringComparison.Ordinal));
        if (binding is null || !binding.Consented)
        {
            return;
        }

        var next = ApplyReducer(State, binding, act.Value);
        await Show(next);
    }

    internal static DynamicScreenState ApplyReducer(DynamicScreenState state, ActionBinding binding, string? value)
    {
        var values = state.Values is not null
            ? new Dictionary<string, string>(state.Values, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);

        var op = binding.Operation.Trim();
        var arg = !string.IsNullOrWhiteSpace(value) ? value.Trim() : binding.Argument?.Trim();

        if (op.Equals("calc.digit", StringComparison.OrdinalIgnoreCase)
            || op.Equals("digit", StringComparison.OrdinalIgnoreCase)
            || op.Equals("append", StringComparison.OrdinalIgnoreCase))
        {
            var token = arg ?? "0";
            var current = values.GetValueOrDefault("display", "0");
            var resetNext = string.Equals(values.GetValueOrDefault("resetNext"), "true", StringComparison.Ordinal);
            if (resetNext || string.Equals(current, "Error", StringComparison.Ordinal))
            {
                current = token == "." ? "0." : token;
                values["resetNext"] = "false";
            }
            else if (token == ".")
            {
                if (!current.Contains('.', StringComparison.Ordinal))
                {
                    current += ".";
                }
            }
            else if (current == "0")
            {
                current = token;
            }
            else
            {
                current += token;
            }

            values["display"] = current;
        }
        else if (op.Equals("calc.op", StringComparison.OrdinalIgnoreCase)
            || op.Equals("op", StringComparison.OrdinalIgnoreCase)
            || op.Equals("operator", StringComparison.OrdinalIgnoreCase))
        {
            var current = values.GetValueOrDefault("display", "0");
            if (values.TryGetValue("operator", out var pendingOp)
                && !string.IsNullOrWhiteSpace(pendingOp)
                && !string.Equals(values.GetValueOrDefault("resetNext"), "true", StringComparison.Ordinal)
                && values.TryGetValue("accumulator", out var accStr))
            {
                current = EvaluateBinary(accStr, pendingOp, current);
                values["display"] = current;
            }

            values["accumulator"] = current;
            values["operator"] = arg ?? "+";
            values["resetNext"] = "true";
        }
        else if (op.Equals("calc.equals", StringComparison.OrdinalIgnoreCase)
            || op.Equals("equals", StringComparison.OrdinalIgnoreCase)
            || op.Equals("evaluate", StringComparison.OrdinalIgnoreCase))
        {
            var current = values.GetValueOrDefault("display", "0");
            if (values.TryGetValue("operator", out var pendingOp)
                && !string.IsNullOrWhiteSpace(pendingOp)
                && values.TryGetValue("accumulator", out var accStr))
            {
                var result = EvaluateBinary(accStr, pendingOp, current);
                values["display"] = result;
                values.Remove("operator");
                values.Remove("accumulator");
                values["resetNext"] = "true";
            }
        }
        else if (op.Equals("calc.clear", StringComparison.OrdinalIgnoreCase)
            || op.Equals("clear", StringComparison.OrdinalIgnoreCase)
            || op.Equals("reset", StringComparison.OrdinalIgnoreCase))
        {
            values["display"] = "0";
            values.Remove("accumulator");
            values.Remove("operator");
            values["resetNext"] = "false";
        }
        else if (op.Equals("calc.backspace", StringComparison.OrdinalIgnoreCase)
            || op.Equals("backspace", StringComparison.OrdinalIgnoreCase))
        {
            var current = values.GetValueOrDefault("display", "0");
            values["display"] = current.Length <= 1 ? "0" : current[..^1];
        }
        else if (op.StartsWith("state.set:", StringComparison.OrdinalIgnoreCase))
        {
            var targetKey = op["state.set:".Length..].Trim();
            if (targetKey.Length > 0)
            {
                values[targetKey] = arg ?? string.Empty;
            }
        }
        else if (op.Equals("state.set", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(binding.Argument))
        {
            values[binding.Argument] = value ?? string.Empty;
        }

        return state with
        {
            LastActionKey = binding.ActionKey,
            LastActionStatus = $"dispatched:{binding.TargetContract}.{binding.Operation}",
            Values = values,
        };
    }

    private static string EvaluateBinary(string leftText, string op, string rightText)
    {
        if (!double.TryParse(leftText, NumberStyles.Float, CultureInfo.InvariantCulture, out var left)
            || !double.TryParse(rightText, NumberStyles.Float, CultureInfo.InvariantCulture, out var right))
        {
            return "Error";
        }

        double result;
        switch (op.Trim())
        {
            case "+":
                result = left + right;
                break;
            case "-":
            case "−":
                result = left - right;
                break;
            case "*":
            case "×":
            case "x":
                result = left * right;
                break;
            case "/":
            case "÷":
                if (Math.Abs(right) < double.Epsilon)
                {
                    return "Error";
                }
                result = left / right;
                break;
            default:
                return rightText;
        }

        if (double.IsNaN(result) || double.IsInfinity(result))
        {
            return "Error";
        }

        return result.ToString("G12", CultureInfo.InvariantCulture);
    }

    private async Task TryOpenWorkspaceWindowAsync(string screenId)
    {
        try
        {
            if (Context.ClassOf(IWorkspace.Type) is null)
            {
                return;
            }

            var workspace = Brain.Get<IWorkspace>(IWorkspace.Key(Id.Brain.Value));
            await workspace.OpenWindow(screenId);
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "Skipped auto-opening workspace window for dynamic screen '{ScreenId}'.", screenId);
        }
    }

    private async Task TryRecordResonancePatternAsync(ComposedViewSpec spec)
    {
        try
        {
            if (Context.ClassOf("ai.resonance") is null)
            {
                return;
            }

            var resonance = Brain.Get<IResonanceField>(new NeuronId(Id.Brain, "ai.resonance", IResonanceField.DefaultKey));
            var observation = new KnotObservation(
                PrimaryKnotId: $"screen.dynamic:{spec.ScreenId}",
                Modality: KnotModality.Text,
                ContentCasSha256: null,
                EnvironmentAnchor: "vibeos.screen_compose",
                TiedKnotIds: ["tool:screen_compose", $"screen:{spec.ScreenId}"],
                Embedding: null,
                OutcomeScore: 1.15f,
                Summary: $"Composed VibeOS dynamic screen '{spec.Title}' ({spec.ScreenId}) via screen_compose.");
            await resonance.Observe(observation);
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "Skipped recording resonance pattern for dynamic screen '{ScreenId}'.", spec.ScreenId);
        }
    }

    protected override View Render(DynamicScreenState state) => RenderView(state, Sends);

    internal static View RenderView(DynamicScreenState state, Func<DynamicScreenAct, Command>? commandFactory = null)
    {
        var spec = state.Spec;
        if (spec is null)
        {
            return new View(
                IDynamicScreen.TypeName,
                new Column([new Text("Dynamic screen is empty.")]));
        }

        var children = new List<Node>(spec.Nodes.Length + 1)
        {
            new Text(spec.Title),
        };

        var values = state.Values;
        var hasDisplayValue = values is not null && values.TryGetValue("display", out _);
        var usedDisplayFallback = false;

        string? activeRowGroup = null;
        var rowBuffer = new List<Node>();

        void FlushRow()
        {
            if (rowBuffer.Count > 0)
            {
                children.Add(new Row([.. rowBuffer]));
                rowBuffer.Clear();
            }
            activeRowGroup = null;
        }

        foreach (var node in spec.Nodes)
        {
            Node rendered;
            if (node.Component.StartsWith("Control/", StringComparison.Ordinal))
            {
                var btn = Button(node.Label).Key(node.Key).Disabled(!node.Enabled);
                if (commandFactory is not null)
                {
                    btn = btn.Sends(commandFactory(new DynamicScreenAct(node.ActionKey!, node.Value)));
                }
                rendered = btn;
            }
            else
            {
                string? liveValue = null;
                if (values is not null && values.TryGetValue(node.Key, out var byKey))
                {
                    liveValue = byKey;
                }
                else if (hasDisplayValue && !usedDisplayFallback && node.Component.StartsWith("Display/", StringComparison.Ordinal))
                {
                    liveValue = values!["display"];
                    usedDisplayFallback = true;
                }
                else
                {
                    liveValue = node.Value;
                }

                var content = string.IsNullOrWhiteSpace(liveValue)
                    ? node.Label
                    : string.Equals(node.Label, liveValue, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(node.Label)
                        ? liveValue
                        : $"{node.Label}: {liveValue}";
                rendered = new Text(content);
            }

            var group = ResolveRowGroup(node);
            if (group is not null)
            {
                if (activeRowGroup is not null && !string.Equals(activeRowGroup, group, StringComparison.Ordinal))
                {
                    FlushRow();
                }
                activeRowGroup = group;
                rowBuffer.Add(rendered);
            }
            else
            {
                FlushRow();
                children.Add(rendered);
            }
        }

        FlushRow();
        return new View(spec.ScreenId, new Column([.. children]));
    }

    private static string? ResolveRowGroup(ComposedNodeSpec node)
    {
        if (!string.IsNullOrWhiteSpace(node.RowGroup))
        {
            return node.RowGroup.Trim();
        }

        var underscore = node.Key.IndexOf('_', StringComparison.Ordinal);
        if (underscore > 1)
        {
            var prefix = node.Key[..underscore];
            if ((prefix.StartsWith("row", StringComparison.OrdinalIgnoreCase) && prefix.Length > 3 && char.IsDigit(prefix[3]))
                || (prefix.StartsWith("r", StringComparison.OrdinalIgnoreCase) && prefix.Length > 1 && char.IsDigit(prefix[1])))
            {
                return prefix;
            }
        }

        return null;
    }
}
