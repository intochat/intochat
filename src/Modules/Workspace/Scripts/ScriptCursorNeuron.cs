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
    private NeuronId Subscriber => IScriptCursor.Subscriber(Id.Brain.Value, Id.Key);

    public Task Open(string[] aliases, string? from = null) => held.Hold(Subscriber, aliases, State.Position, ParseSource(from));

    public Task Ack(long position, string? from = null) => held.Advance(Subscriber, position, ParseSource(from));

    private static NeuronId? ParseSource(string? from)
    {
        if (string.IsNullOrWhiteSpace(from)) { return null; }
        return NeuronId.TryParse(from, out var id)
            ? id
            : throw new ArgumentException($"'{from}' is not a valid NeuronId.", nameof(from));
    }
}
