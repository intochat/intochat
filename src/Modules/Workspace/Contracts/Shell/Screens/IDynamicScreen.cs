using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;
using DigitalBrain.Units;

namespace IntoChat.OS.Modules.Flutter.Screens;

/// <summary>
/// A dynamic VibeOS screen neuron (<c>screen.dynamic</c>) that composes a declarative UI from a validated
/// <see cref="ComposedViewSpec"/> constrained to the runtime <c>DesignComponentCatalog</c> allow-list
/// and an explicit <see cref="ActionBinding"/> table.
/// </summary>
[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
[HideFromAgentTools]
public interface IDynamicScreen : IScreen
{
    const string TypeName = "screen.dynamic";
    const string DefaultKey = "main";

    static string Key(string brainId, string screenId = DefaultKey)
        => string.IsNullOrWhiteSpace(screenId) ? $"{brainId}/{DefaultKey}" : $"{brainId}/{screenId.Trim()}";

    /// <summary>Validates and publishes a <see cref="ComposedViewSpec"/> fail-closed.</summary>
    Task<DynamicScreenComposeResult> Compose(ComposedViewSpec spec);

    /// <summary>Compiles compact <c>&lt;a2ui&gt;...&lt;/a2ui&gt;</c> Express DSL and publishes it fail-closed.</summary>
    Task<DynamicScreenComposeResult> ComposeDsl(string dsl, string? screenId = null);

    /// <summary>
    /// Forks an existing dynamic screen into this screen id, preserving consented <see cref="ActionBinding"/>s
    /// while optionally overriding the title or view specification.
    /// </summary>
    Task<DynamicScreenComposeResult> Fork(string sourceScreenId, string? newTitle = null, ComposedViewSpec? overrideSpec = null);

    /// <summary>Returns the currently published <see cref="ComposedViewSpec"/>, or null if not yet composed.</summary>
    [ReadOnlyCall]
    Task<ComposedViewSpec?> ReadSpec();
}

/// <summary>A single UI node in a <see cref="ComposedViewSpec"/>.</summary>
[GenerateSerializer, Alias("ui.composed-node")]
public sealed record ComposedNodeSpec(
    [property: Id(0)] string Key,
    [property: Id(1)] string Component,
    [property: Id(2)] string Label,
    [property: Id(3)] string? Value = null,
    [property: Id(4)] string? SemanticToken = null,
    [property: Id(5)] string? ActionKey = null,
    [property: Id(6)] bool Enabled = true,
    [property: Id(7)] string? RowGroup = null,
    [property: Id(8)] ComposedNodeSpec[]? Children = null,
    [property: Id(9)] string? BindPath = null);

/// <summary>An explicit action binding connecting an interactive node to a consented <c>[EntityContract]</c> facade.</summary>
[GenerateSerializer, Alias("ui.action-binding")]
public sealed record ActionBinding(
    [property: Id(0)] string ActionKey,
    [property: Id(1)] string TargetContract,
    [property: Id(2)] string Operation,
    [property: Id(3)] bool Consented = true,
    [property: Id(4)] string? Argument = null);

/// <summary>Declarative specification for a runtime-composed dynamic screen.</summary>
[GenerateSerializer, Alias("ui.composed-view-spec")]
public sealed record ComposedViewSpec(
    [property: Id(0)] string ScreenId,
    [property: Id(1)] string Title,
    [property: Id(2)] ComposedNodeSpec[] Nodes,
    [property: Id(3)] ActionBinding[] Actions,
    [property: Id(4)] string? SurfaceToken = null);

/// <summary>Result of validating and publishing a <see cref="ComposedViewSpec"/>.</summary>
[GenerateSerializer, Alias("ui.dynamic-screen-compose-result")]
public sealed record DynamicScreenComposeResult(
    [property: Id(0)] bool Accepted,
    [property: Id(1)] string ScreenId,
    [property: Id(2)] long Generation,
    [property: Id(3)] string[] Violations,
    [property: Id(4)] PublishedView? View = null);

/// <summary>Signal dispatched when a user or agent activates a bound interactive node on a dynamic screen.</summary>
[Signal("screen.dynamic.act")]
public sealed record DynamicScreenAct(string ActionKey, string? Value = null) : Signal;
