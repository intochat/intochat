using Google.Software.Gmail.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace Google.Software.Gmail.Internal;

[GenerateSerializer]
internal sealed class GmailMailboxState
{
    [Id(0)] public Dictionary<string, EmailThreadDto> Threads { get; set; } = new(StringComparer.Ordinal);
}

[GrainType(IGmailMailbox.TypeName)]
internal sealed class GmailMailbox(
    [PersistentState("gmail-mailbox", "brain-state")] IPersistentState<GmailMailboxState> state,
    GmailApiClient api)
    : Neuron<GmailMailboxState>(state), IGmailMailbox
{
    public async Task<int> SyncInboxAsync(CancellationToken ct = default)
    {
        var threads = await api.ListInboxThreadsAsync(Id.Key, ct);
        var added = 0;
        foreach (var thread in threads)
        {
            if (State.Threads.TryAdd(thread.ThreadId, thread))
            {
                var signal = new EmailThreadArrived(Id.Key, thread.ThreadId, thread.Subject, thread.Sender);
                await Emit(signal, ct);
                if (Services.GetService<IGrainSignalSink>() is { } sink)
                {
                    await sink.PublishAsync(Id, signal, ephemeral: false, ct);
                }

                added++;
            }
        }

        await Store(State);
        return added;
    }

    public Task<EmailThreadDto[]> ListThreadsAsync(CancellationToken ct = default)
        => Task.FromResult(State.Threads.Values.ToArray());
}
