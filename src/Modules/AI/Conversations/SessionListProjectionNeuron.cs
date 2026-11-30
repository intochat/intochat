using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Conversations;

/// <summary>
/// DigitalBrain reactive projection that keeps <see cref="IThreadDirectory"/> synchronized
/// with human activity published by <see cref="IConversation"/> via <see cref="ConversationChanged"/>.
/// </summary>
[Neuron(NeuronType)]
[Reacts(typeof(IConversation), typeof(ConversationChanged))]
internal sealed partial class SessionListProjectionNeuron(ILogger<SessionListProjectionNeuron>? logger = null)
    : Neuron
{
    internal const string NeuronType = "conversation.session-list";

    [Slot(Key = IThreadDirectory.DefaultKey, Required = false)]
    private partial IThreadDirectory? ThreadDirectory { get; }

    private ILogger Logger => (ILogger?)logger ?? OsConsoleLog.For<SessionListProjectionNeuron>();

    [On]
    public async Task On(ConversationChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        // A person's message names and dates the thread; any new line (the assistant's too) becomes its preview.
        if ((changed.ActivityText is null && changed.LatestLine is null) || !Threads.IsLocalId(changed.Id.Value))
        {
            return;
        }

        try
        {
            if (ThreadDirectory is { } directory)
            {
                await directory.Touch(changed.Id.Value, changed.ActivityText, changed.LatestLine);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Logger.LogDebug(error, "Thread directory could not be touched for conversation {ConversationId}.", changed.Id);
        }
    }
}
