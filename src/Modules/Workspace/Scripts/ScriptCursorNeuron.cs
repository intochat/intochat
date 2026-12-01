using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Apps.Scripts;

// The position a script kept here before its cursor became a held synapse. It is read forward once, as where a script's first
// synapse starts, and never written again.
[GenerateSerializer, Alias("scripts.cursor-state")]
internal sealed record ScriptCursorState([property: Id(0)] long Position)
{
    public ScriptCursorState() : this(0) { }
}

// The script's grant target and the shell of its held streams: each stream's cursor is its own, kept in the journal.
[Neuron("script.cursor")]
internal sealed class ScriptCursorNeuron(IHeldSynapses held) : Neuron<ScriptCursorState>, IScriptCursor
{
    public Task Open(string[] aliases, string? from = null)
    {
        var source = IScriptCursor.Publisher(from);
        // The position kept before held synapses was the script's brain-wide one.
        return held.Hold(new HeldStream(Subscriber(source), aliases, source), source is null ? State.Position : 0);
    }

    public Task Ack(long position, string[] aliases, string? from = null)
    {
        var source = IScriptCursor.Publisher(from);
        return held.Advance(new HeldStream(Subscriber(source), aliases, source), position);
    }

    private NeuronId Subscriber(NeuronId? from) => IScriptCursor.Subscriber(Id.Brain.Value, Id.Key, from);
}
