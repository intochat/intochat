using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Scripts;

// A named script's place in the brain: its held synapse (IHeldSynapses), whose subscriber is Subscriber(brain, script). The key is the
// script's name. A person approves a script by granting it this neuron and the contracts it calls.
[NeuronAlias("script.cursor"), DefaultNeuronType("script.cursor")]
public interface IScriptCursor
{
    // The plain neuron key of a script's cursor, as the edge addresses it.
    static string Key(string brain, string script) => $"{brain}/{script}";

    // The subscriber whose brain-wide synapse the script reads.
    static NeuronId Subscriber(string brain, string script) => new(new BrainId(brain), "script", script);

    // Holds the script's synapse for these [Signal] aliases (optionally scoped to a single publisher NeuronId); a script's first one starts at the brain's present.
    Task Open(string[] aliases, string? from = null);

    // Moves forward only: an older or repeated position changes nothing, so a retried acknowledgement is harmless.
    Task Ack(long position, string? from = null);
}
