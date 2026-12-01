using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Scripts;

// A named script's place in the brain: one held synapse (IHeldSynapses) per follow, whose subscriber is Subscriber(brain, script, from).
// The key is the script's name. A person approves a script by granting it this neuron and the contracts it calls.
[NeuronAlias("script.cursor"), DefaultNeuronType("script.cursor")]
public interface IScriptCursor
{
    // The neuron type of every follow's subscriber.
    const string SubscriberType = "script";

    // The plain neuron key of a script's cursor, as the edge addresses it.
    static string Key(string brain, string script) => $"{brain}/{script}";

    // A script's name: non-blank and without '@', which separates the name from the publisher in a follow's subscriber key.
    static string Name(string script)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(script);
        return script.Contains('@', StringComparison.Ordinal)
            ? throw new ArgumentException($"A script name has no '@': '{script}'.", nameof(script)) : script;
    }

    // The subscriber a follow reads: script/{name} brain-wide, script/{name}@{publisher} from one publisher, so the two follows of
    // one script never share a cursor, and no two scripts share one.
    static NeuronId Subscriber(string brain, string script, NeuronId? from)
        => new(new BrainId(brain), SubscriberType, from is { } publisher ? $"{Name(script)}@{publisher}" : Name(script));

    // The script a follow's subscriber belongs to: the exact inverse of Subscriber, since a name has no '@'.
    static string ScriptOf(NeuronId subscriber) => subscriber.Key.Split('@', 2)[0];

    // The publisher a follow is scoped to, from its wire form; null or blank follows brain-wide.
    static NeuronId? Publisher(string? from)
        => string.IsNullOrWhiteSpace(from) ? null
            : NeuronId.TryParse(from, out var id) ? id : throw new ArgumentException($"'{from}' is not a valid NeuronId.", nameof(from));

    // Holds the follow's stream of exactly these [Signal] aliases, brain-wide or from one publisher. Each alias set is its own stream
    // with its own cursor, so concurrent On streams of one script never move each other's. A new stream starts where the follow's
    // other streams stopped; a script's first brain-wide follow where its old position was, every other first follow at the present.
    Task Open(string[] aliases, string? from = null);

    // Moves the cursor of the stream Open held for the same aliases and publisher. Forward only: an older or repeated position
    // changes nothing, so a retried acknowledgement is harmless.
    Task Ack(long position, string[] aliases, string? from = null);
}
