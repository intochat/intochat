/*
# Dynamic Screen
Role: VibeOS
Shipped: true
Operations: compose, act

Runtime-composed VibeOS dynamic screen neuron (`screen.dynamic`). Accepts a `ComposedViewSpec`
validated fail-closed by `DynamicScreenGate` against the runtime `DesignComponentCatalog` allow-list
and explicit consented `[EntityContract]` `ActionBinding` entries.
*/
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Modules.Flutter.Screens;

/// <summary>Persisted state of a <see cref="DynamicScreenNeuron"/>.</summary>
[GenerateSerializer, Alias("ui.dynamic-screen-state")]
public sealed record DynamicScreenState(
    [property: Id(0)] ComposedViewSpec? Spec = null,
    [property: Id(1)] long Generation = 0,
    [property: Id(2)] string? LastActionKey = null,
    [property: Id(3)] string? LastActionStatus = null)
{
    public DynamicScreenState() : this(null, 0, null, null) { }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(DynamicScreenState))]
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
public sealed partial class DynamicScreenNeuron : Screen<DynamicScreenState>, IDynamicScreen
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

        var nextGeneration = State.Generation + 1;
        var next = State with
        {
            Spec = spec,
            Generation = nextGeneration,
            LastActionStatus = "composed",
        };

        await Show(next);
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

        var next = State with
        {
            LastActionKey = binding.ActionKey,
            LastActionStatus = $"dispatched:{binding.TargetContract}.{binding.Operation}",
        };

        await Show(next);
    }

    protected override View Render(DynamicScreenState state)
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

        foreach (var node in spec.Nodes)
        {
            if (node.Component.StartsWith("Control/", StringComparison.Ordinal))
            {
                var cmd = Sends(new DynamicScreenAct(node.ActionKey!, node.Value));
                children.Add(Button(node.Label).Key(node.Key).Disabled(!node.Enabled).Sends(cmd));
            }
            else
            {
                var content = string.IsNullOrWhiteSpace(node.Value)
                    ? node.Label
                    : $"{node.Label}: {node.Value}";
                children.Add(new Text(content));
            }
        }

        return new View(spec.ScreenId, new Column([.. children]));
    }
}
