using DigitalBrain.Contracts;
using DigitalBrain.State;

namespace IntoChat.OS.Modules.Google.Gmail;

[NeuronAlias("gmail.mailbox-index"), DefaultNeuronType(GmailMailboxIndex.Type)]
internal interface IGmailMailboxIndex
{
    Task Add(string connectionKey);
    Task Remove(string connectionKey);
    [ReadOnlyCall] Task<string[]> Read();

    static string MailboxRelativeKey(string emailAddress)
        => $"mailbox/{emailAddress.Trim().ToLowerInvariant()}";
}

[ExportableState]
internal sealed record GmailMailboxIndexState
{
    public string[] Keys { get; init; } = [];
}

[DigitalBrain.Signal("gmail.mailbox-index-changed")]
internal sealed record GmailMailboxIndexChanged(string[] Keys) : DigitalBrain.Signal;

[DigitalBrain.Neurons.Neuron(Type, State = "gmail-mailbox-index")]
internal sealed class GmailMailboxIndex : DigitalBrain.Neurons.Neuron<GmailMailboxIndexState>, IGmailMailboxIndex
{
    public const string Type = "gmail.mailbox-index";

    public Task<string[]> Read() => Task.FromResult(State.Keys);

    public Task Add(string connectionKey) => Keep([.. State.Keys.Append(connectionKey).Distinct(StringComparer.Ordinal)]);

    public Task Remove(string connectionKey) => Keep([.. State.Keys.Where(key => key != connectionKey)]);

    private Task Keep(string[] keys)
        => keys.SequenceEqual(State.Keys, StringComparer.Ordinal)
            ? Task.CompletedTask
            : Save(State with { Keys = keys }, new GmailMailboxIndexChanged(keys));
}
