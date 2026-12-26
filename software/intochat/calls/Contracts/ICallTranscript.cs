using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Software.Calls.Contracts;

[NeuronAlias(ICallTranscript.Type), DefaultNeuronType(ICallTranscript.Type), DefaultNeuronKey(DefaultKey)]
public interface ICallTranscript : Orleans.IGrainWithStringKey
{
    const string Type = "ai.call-transcript";
    const string DefaultKey = "default";
    const int MaxLines = 2_000;

    const string AssistantSpeakerId = "assistant";

    static NeuronId IdOf(BrainId hostBrain, string roomId) => new(hostBrain, Type, roomId.Trim());

    Task<int> Append(CallTranscriptLine[] lines, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<CallTranscriptLine[]> Read(int skip = 0, int take = 500, CancellationToken ct = default);
}
