using ReadOnlyAttribute = Orleans.Concurrency.ReadOnlyAttribute;
using Orleans.Concurrency;
using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.AI.Agents.Context;

[GenerateSerializer, Alias("ui.introspector.screen-node")]
public sealed record UiScreenNode([property: Id(0)] string Key, [property: Id(1)] string Kind, [property: Id(2)] string Label, [property: Id(3)] string? Value = null);

[GenerateSerializer, Alias("ui.introspector.screen")]
public sealed record UiScreenSnapshot
{
    [Id(0)] public string AppId { get; init; } = "";
    [Id(1)] public string Title { get; init; } = "";
    [Id(2)] public string Kind { get; init; } = "";
    [Id(3)] public long Generation { get; init; }
    [Id(4)] public UiScreenNode[] Nodes { get; init; } = [];
    [Id(5)] public string ViewJson { get; init; } = "";
    [Id(6)] public string Summary { get; init; } = "";
}

[GenerateSerializer, Alias("ui.introspector.report")]
public sealed record UiIntrospectionReport
{
    [Id(0)] public long Revision { get; init; }
    [Id(4)] public string ContextSummary { get; init; } = "";
    [Id(5)] public UiScreenSnapshot[] Screens { get; init; } = [];
}

[Signal("ui.introspector.synced")]
public sealed record UiIntrospectorSynced(string IntrospectorId, long Revision, int ScreenCount) : Signal;

[NeuronAlias(NeuronType), DefaultNeuronType(NeuronType), DefaultNeuronKey(DefaultKey)]
[Description("Reads the screens of this brain through the screen directory, children included, projecting UI awareness into IAgentContext.")]
public interface IUiIntrospector
{
    const string NeuronType = "ui.introspector";
    const string DefaultKey = "default";
    const string DefaultContextKey = "context/ui.state";

    static NeuronId NeuronIdOf(BrainId brain, string key = DefaultKey) => new(brain, NeuronType, key);
    static string Key(BrainId brain, string key = DefaultKey) => NeuronIdOf(brain, key).FullKey();

    [Description("Read one screen of this brain by app name (for example \"tasks\") through the screen directory: its title, generation, the keyed nodes it draws (a child's nodes under the child key path, \"panel/save\") and its view JSON. Null when no screen answers to the name.")]
    [ReadOnly, AlwaysInterleave] Task<UiScreenSnapshot?> InspectScreen(string appId);

    [Description("Read every screen open in this brain's workspace through the screen directory, children included.")]
    [ReadOnly, AlwaysInterleave] Task<UiScreenSnapshot[]> InspectOpenScreens();

    [Description("Synchronize a compact summary of the open screens into an IAgentContext slice (defaults to context/ui.state).")]
    Task<UiIntrospectionReport> SyncContext(string contextKey = DefaultContextKey);
}
