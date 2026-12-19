using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Workspace;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Flutter.Screens;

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

[Neuron(IDynamicScreen.TypeName)]
[OwnerSurface]
public sealed partial class DynamicScreenNeuron(ILogger<DynamicScreenNeuron>? logger = null) : Screen<DynamicScreenState>, IDynamicScreen
{
    static DynamicScreenNeuron() => RuntimeProtocol.Register(WorkspaceJsonContext.Default);

    public async Task<DynamicScreenComposeResult> Compose(ComposedViewSpec spec)
    {
        var violations = DynamicScreenGate.Validate(spec);
        if (violations.Length > 0)
        {
            return new DynamicScreenComposeResult(false, spec?.ScreenId ?? string.Empty, State.Generation, violations, null);
        }

        var nextGeneration = State.Generation + 1;
        var next = State with
        {
            Spec = spec,
            Generation = nextGeneration,
            LastActionStatus = "composed",
            Values = DynamicScreenReducer.ExtractInitialValues(spec!.Nodes),
        };
        await Show(next);
        await TryOpenWorkspaceWindowAsync(spec.ScreenId);
        await TryRecordResonancePatternAsync(spec);
        return new DynamicScreenComposeResult(true, spec.ScreenId, nextGeneration, [], await Read());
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

        var sourceSpec = await Brain.Get<IDynamicScreen>(IDynamicScreen.Key(Id.Brain.Value, sourceScreenId.Trim())).ReadSpec();
        if (sourceSpec is null && overrideSpec is null)
        {
            return new DynamicScreenComposeResult(false, Id.Key, State.Generation, [$"Source screen '{sourceScreenId}' has no published spec to fork."], null);
        }

        var targetScreenId = !string.IsNullOrWhiteSpace(overrideSpec?.ScreenId) ? overrideSpec.ScreenId : Id.Key;
        var forked = new ComposedViewSpec(
            targetScreenId,
            !string.IsNullOrWhiteSpace(newTitle) ? newTitle.Trim() : (overrideSpec?.Title ?? sourceSpec?.Title ?? targetScreenId),
            overrideSpec?.Nodes is { Length: > 0 } ? overrideSpec.Nodes : (sourceSpec?.Nodes ?? []),
            MergeConsentedActions(sourceSpec?.Actions, overrideSpec?.Actions),
            overrideSpec?.SurfaceToken ?? sourceSpec?.SurfaceToken);
        return await Compose(forked);
    }

    [ReadOnlyCall]
    public Task<ComposedViewSpec?> ReadSpec() => Task.FromResult(State.Spec);

    [On]
    public async Task OnAct(DynamicScreenAct act)
    {
        ArgumentNullException.ThrowIfNull(act);
        if (State.Spec is not { } spec) { return; }
        var binding = Array.Find(spec.Actions, a => string.Equals(a.ActionKey, act.ActionKey, StringComparison.Ordinal));
        if (binding is null || !binding.Consented) { return; }
        await Show(DynamicScreenReducer.Apply(State, binding, act.Value));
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
            if (action is not null && action.Consented && !string.IsNullOrWhiteSpace(action.ActionKey)) { merged[action.ActionKey] = action; }
        }
        foreach (var action in overrideActions ?? [])
        {
            if (action is not null && !string.IsNullOrWhiteSpace(action.ActionKey)) { merged[action.ActionKey] = action; }
        }
        return [.. merged.Values];
    }

    private async Task TryOpenWorkspaceWindowAsync(string screenId)
    {
        try
        {
            if (Context.ClassOf(IWorkspace.Type) is null) { return; }
            await Brain.Get<IWorkspace>(IWorkspace.Key(Id.Brain.Value)).OpenWindow(screenId);
        }
        catch (Exception ex) { if (logger is not null) { LogOpenWindowSkipped(logger, ex, screenId); } }
    }

    private async Task TryRecordResonancePatternAsync(ComposedViewSpec spec)
    {
        try
        {
            if (Context.ClassOf("ai.resonance") is null) { return; }
            var resonance = Brain.Get<IResonanceField>(new NeuronId(Id.Brain, "ai.resonance", IResonanceField.DefaultKey));
            await resonance.Observe(new KnotObservation(
                $"screen.dynamic:{spec.ScreenId}", KnotModality.Text, null, "vibeos.screen_compose",
                ["tool:screen_compose", $"screen:{spec.ScreenId}"], null, 1.15f,
                $"Composed VibeOS dynamic screen '{spec.Title}' ({spec.ScreenId}) via screen_compose."));
        }
        catch (Exception ex) { if (logger is not null) { LogResonanceSkipped(logger, ex, spec.ScreenId); } }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped auto-opening workspace window for dynamic screen '{ScreenId}'.")]
    private static partial void LogOpenWindowSkipped(ILogger logger, Exception error, string screenId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped recording resonance pattern for dynamic screen '{ScreenId}'.")]
    private static partial void LogResonanceSkipped(ILogger logger, Exception error, string screenId);
}
