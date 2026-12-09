using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Calls;

/// <summary>
/// The durable transcript of one call, owned by the brain that hosts the call. It is written by
/// whoever transcribes the room (the kernel scribe today) and read by late joiners, reconnects and
/// the post-call summary. Live captions are a separate, ephemeral channel.
/// </summary>
[NeuronAlias(ICallTranscript.Type), DefaultNeuronType(ICallTranscript.Type), DefaultNeuronKey(DefaultKey)]
public interface ICallTranscript
{
    const string Type = "ai.call-transcript";
    const string DefaultKey = "default";
    const int MaxLines = 2_000;

    /// <summary>The stable speaker id used for the assistant's own lines.</summary>
    const string AssistantSpeakerId = "assistant";

    static NeuronId IdOf(BrainId hostBrain, string roomId) => new(hostBrain, Type, roomId.Trim());

    /// <summary>
    /// Appends finals (and replaces interims with the same <see cref="CallTranscriptLine.TurnId"/>).
    /// A final line never gets overwritten by an interim one, and re-delivery of the same turn is a no-op.
    /// </summary>
    Task<int> Append(CallTranscriptLine[] lines, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<CallTranscriptLine[]> Read(int skip = 0, int take = 500, CancellationToken ct = default);
}
