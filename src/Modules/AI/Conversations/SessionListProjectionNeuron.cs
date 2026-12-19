using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Conversations;

[Neuron(NeuronType)]
[Reacts(typeof(IConversation), typeof(ConversationChanged))]
internal sealed class SessionListProjectionNeuron(ILogger<SessionListProjectionNeuron>? logger = null) : Neuron
{
    internal const string NeuronType = "conversation.session-list";
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SessionListProjectionNeuron>.Instance;

    [On]
    public async Task On(ConversationChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if ((changed.ActivityText is null && changed.LatestLine is null) || !Threads.IsLocalId(changed.Id.Value))
        {
            return;
        }

        try
        {
            await Brain.Get<IThreadDirectory>().Touch(changed.Id.Value, changed.ActivityText, changed.LatestLine);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Thread directory could not be touched for conversation {ConversationId}.", changed.Id);
        }
    }
}
