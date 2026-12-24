using IntoChat.Kernel;
using IntoChat.UI;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Modules.Apps.Scripts;

[GenerateSerializer, Alias("scripts.cursor-state")]
internal sealed record ScriptCursorState([property: Id(0)] long Position)
{
    public ScriptCursorState() : this(0) { }
}

internal interface IScriptCursorGrain : IScriptCursor, IGrainWithStringKey;

[GrainType("script.cursor")]
internal sealed class ScriptCursorNeuron(
    [PersistentState("script-cursor", "brain-state")] IPersistentState<ScriptCursorState> state,
    IHeldSynapses held) : AggregateGrainBase<ScriptCursorState>(state), IScriptCursorGrain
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
