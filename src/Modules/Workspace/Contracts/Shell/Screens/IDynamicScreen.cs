using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;
using DigitalBrain.Units;

namespace IntoChat.OS.Modules.Flutter.Screens;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
[HideFromAgentTools]
public interface IDynamicScreen : IScreen
{
    const string TypeName = "screen.dynamic";
    const string DefaultKey = "main";

    static string Key(string brainId, string screenId = DefaultKey)
        => string.IsNullOrWhiteSpace(screenId) ? $"{brainId}/{DefaultKey}" : $"{brainId}/{screenId.Trim()}";

    Task<DynamicScreenComposeResult> Compose(ComposedViewSpec spec);

    Task<DynamicScreenComposeResult> ComposeDsl(string dsl, string? screenId = null);

    Task<DynamicScreenComposeResult> Fork(string sourceScreenId, string? newTitle = null, ComposedViewSpec? overrideSpec = null);

    [ReadOnlyCall]
    Task<ComposedViewSpec?> ReadSpec();
}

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

[GenerateSerializer, Alias("ui.action-binding")]
public sealed record ActionBinding(
    [property: Id(0)] string ActionKey,
    [property: Id(1)] string TargetContract,
    [property: Id(2)] string Operation,
    [property: Id(3)] bool Consented = true,
    [property: Id(4)] string? Argument = null);

[GenerateSerializer, Alias("ui.composed-view-spec")]
public sealed record ComposedViewSpec(
    [property: Id(0)] string ScreenId,
    [property: Id(1)] string Title,
    [property: Id(2)] ComposedNodeSpec[] Nodes,
    [property: Id(3)] ActionBinding[] Actions,
    [property: Id(4)] string? SurfaceToken = null);

[GenerateSerializer, Alias("ui.dynamic-screen-compose-result")]
public sealed record DynamicScreenComposeResult(
    [property: Id(0)] bool Accepted,
    [property: Id(1)] string ScreenId,
    [property: Id(2)] long Generation,
    [property: Id(3)] string[] Violations,
    [property: Id(4)] PublishedView? View = null);

[Signal("screen.dynamic.act")]
public sealed record DynamicScreenAct(string ActionKey, string? Value = null) : Signal;
