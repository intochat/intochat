/*
# Dynamic Screen
Role: VibeOS
Shipped: true
Operations: compose, fork, act

Runtime-composed VibeOS dynamic screen neuron (`screen.dynamic`). Accepts a `ComposedViewSpec`
validated fail-closed by `DynamicScreenGate` against the runtime `DesignComponentCatalog` allow-list
and explicit consented `[EntityContract]` `ActionBinding` entries.
*/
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
using Microsoft.Extensions.Logging;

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
[JsonSerializable(typeof(ComposedNodeSpec[]))]
[JsonSerializable(typeof(ActionBinding))]
[JsonSerializable(typeof(ActionBinding[]))]
[JsonSerializable(typeof(DynamicScreenComposeResult))]
[JsonSerializable(typeof(DynamicScreenAct))]
public sealed partial class DynamicScreenJsonContext : JsonSerializerContext;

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

        var nextGeneration = State.Generation + 1;
        var next = State with
        {
            Spec = spec,
            Generation = nextGeneration,
            LastActionStatus = "composed",
            Values = DynamicScreenReducer.ExtractInitialValues(spec.Nodes),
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

    public Task<DynamicScreenComposeResult> ComposeDsl(string dsl, string? screenId = null)
    {
        var effectiveId = !string.IsNullOrWhiteSpace(screenId) ? screenId.Trim() : Id.Key;
        if (!A2uiExpressCompiler.TryCompile(dsl, effectiveId, out var spec, out var error) || spec is null)
        {
            return Task.FromResult(new DynamicScreenComposeResult(false, effectiveId, State.Generation, [error ?? "Invalid A2UI Express DSL."], null));
        }

        return Compose(spec);
    }

    public async Task<DynamicScreenComposeResult> Fork(string sourceScreenId, string? newTitle = null, ComposedViewSpec? overrideSpec = null)
    {
        if (string.IsNullOrWhiteSpace(sourceScreenId))
        {
            return new DynamicScreenComposeResult(false, Id.Key, State.Generation, ["sourceScreenId must not be empty."], null);
        }

        var source = Brain.Get<IDynamicScreen>(IDynamicScreen.Key(Id.Brain.Value, sourceScreenId.Trim()));
        var sourceSpec = await source.ReadSpec();
        if (sourceSpec is null && overrideSpec is null)
        {
            return new DynamicScreenComposeResult(false, Id.Key, State.Generation, [$"Source screen '{sourceScreenId}' has no published spec to fork."], null);
        }

        var mergedActions = MergeConsentedActions(sourceSpec?.Actions, overrideSpec?.Actions);
        var targetScreenId = !string.IsNullOrWhiteSpace(overrideSpec?.ScreenId) ? overrideSpec.ScreenId : Id.Key;
        var forked = new ComposedViewSpec(
            ScreenId: targetScreenId,
            Title: !string.IsNullOrWhiteSpace(newTitle) ? newTitle.Trim() : (overrideSpec?.Title ?? sourceSpec?.Title ?? targetScreenId),
            Nodes: overrideSpec?.Nodes is { Length: > 0 } ? overrideSpec.Nodes : (sourceSpec?.Nodes ?? []),
            Actions: mergedActions,
            SurfaceToken: overrideSpec?.SurfaceToken ?? sourceSpec?.SurfaceToken);

        return await Compose(forked);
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

        var next = DynamicScreenReducer.Apply(State, binding, act.Value);
        await Show(next);
    }

    internal static DynamicScreenState ApplyReducer(DynamicScreenState state, ActionBinding binding, string? value)
        => DynamicScreenReducer.Apply(state, binding, value);

    protected override View Render(DynamicScreenState state) => DynamicScreenRenderer.Render(state, Sends);

    internal static View RenderView(DynamicScreenState state, Func<DynamicScreenAct, Command>? commandFactory = null)
        => DynamicScreenRenderer.Render(state, commandFactory);

    private static ActionBinding[] MergeConsentedActions(ActionBinding[]? sourceActions, ActionBinding[]? overrideActions)
    {
        var merged = new Dictionary<string, ActionBinding>(StringComparer.Ordinal);
        foreach (var action in sourceActions ?? [])
        {
            if (action is not null && action.Consented && !string.IsNullOrWhiteSpace(action.ActionKey))
            {
                merged[action.ActionKey] = action;
            }
        }
        foreach (var action in overrideActions ?? [])
        {
            if (action is not null && !string.IsNullOrWhiteSpace(action.ActionKey))
            {
                merged[action.ActionKey] = action;
            }
        }
        return [.. merged.Values];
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
}
