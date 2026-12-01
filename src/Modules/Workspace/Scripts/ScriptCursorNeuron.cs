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

// The script's grant target and its held synapse's shell: the cursor itself is the synapse's, kept in the journal.
[Neuron("script.cursor")]
internal sealed class ScriptCursorNeuron(IHeldSynapses held) : Neuron<ScriptCursorState>, IScriptCursor
{
    public Task Open(string[] aliases, string? from = null)
    {
        var source = IScriptCursor.Publisher(from);
        // The position kept before held synapses was the script's brain-wide one.
        return held.Hold(Subscriber(source), aliases, source is null ? State.Position : 0, source);
    }

    public Task Ack(long position, string? from = null)
    {
        var source = IScriptCursor.Publisher(from);
        return held.Advance(Subscriber(source), position, source);
    }

    private NeuronId Subscriber(NeuronId? from) => IScriptCursor.Subscriber(Id.Brain.Value, Id.Key, from);
}
