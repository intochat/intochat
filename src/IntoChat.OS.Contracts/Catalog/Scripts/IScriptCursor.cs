using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Scripts;

// Where a named script stopped reading the brain's signals: the last brain position it acknowledged. Follow starts after it.
// The key is the script's name. A person approves a script by granting it this neuron and the contracts it calls.
[NeuronAlias("script.cursor"), DefaultNeuronType("script.cursor")]
public interface IScriptCursor
{
    // The plain neuron key of a script's cursor, as the edge addresses it.
    static string Key(string brain, string script) => $"{brain}/{script}";

    [ReadOnlyCall]
    Task<long> Position();

    // Moves forward only: an older or repeated position changes nothing, so a retried acknowledgement is harmless.
    Task Ack(long position);
}
