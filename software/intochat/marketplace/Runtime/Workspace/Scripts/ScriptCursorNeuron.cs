using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Scripts;

[GenerateSerializer, Alias("scripts.cursor-state")]
internal sealed record ScriptCursorState([property: Id(0)] long Position)
{
    public ScriptCursorState() : this(0) { }
}

internal interface IScriptCursorGrain : IScriptCursor, IGrainWithStringKey;

[GrainType("script.cursor")]
internal sealed class ScriptCursorNeuron(
    [PersistentState("script-cursor", "brain-state")] IPersistentState<ScriptCursorState> state,
    IHeldSynapses held) : Neuron<ScriptCursorState>(state), IScriptCursorGrain
{
    public Task Open(string[] aliases, string? from = null)
    {
        var source = IScriptCursor.Publisher(from);
        return held.Hold(new HeldStream(Subscriber(source), aliases, source), source is null ? State.Position : 0);
    }

    public Task Ack(long position, string[] aliases, string? from = null)
    {
        var source = IScriptCursor.Publisher(from);
        return held.Advance(new HeldStream(Subscriber(source), aliases, source), position);
    }

    private NeuronId Subscriber(NeuronId? from) => IScriptCursor.Subscriber(Id.Brain.Value, Id.Key, from);
}
