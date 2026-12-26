using Orleans.Concurrency;

namespace Google.Software.Gmail.Contracts;

public sealed class GmailOptions
{
    public string ApiBaseUrl { get; set; } = "https://gmail.googleapis.com/";
}

[GenerateSerializer, Immutable, Alias("gmail.thread.dto")]
public sealed record EmailThreadDto(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string Subject,
    [property: Id(2)] string Sender);

[Signal("gmail.thread.arrived")]
[GenerateSerializer, Immutable, Alias("gmail.signal.thread-arrived")]
public sealed record EmailThreadArrived(
    [property: Id(0)] string Mailbox,
    [property: Id(1)] string ThreadId,
    [property: Id(2)] string Subject,
    [property: Id(3)] string Sender) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IGmailMailbox : INeuron
{
    const string TypeName = "gmail.mailbox";

    Task<int> SyncInboxAsync(CancellationToken ct = default);

    [ReadOnly]
    Task<EmailThreadDto[]> ListThreadsAsync(CancellationToken ct = default);
}
