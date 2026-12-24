using IntoChat.Chat;
using IntoChat.Host.Runtime;
using IntoChat.Invocation;

namespace IntoChat.Modules.Apps;

internal sealed class ChatTopologySeed : IBrainTopologySeed
{
    public static readonly ChatTopologySeed Shared = new();

    static ChatTopologySeed()
    {
        RuntimeProtocol.Register(ChatJsonContext.Default);
    }

    public string RootNeuronType => ChatDefaults.ShelfNeuronType;

    public NeuronId RootId(BrainId brainId) => ChatDefaults.ShelfId(brainId);

    public ISynapse[] SystemSynapses(BrainId brainId) => ChatDefaults.SystemSynapses(brainId);
}
