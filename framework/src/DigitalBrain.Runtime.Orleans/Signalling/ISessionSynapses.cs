using DigitalBrain.Contracts;

namespace DigitalBrain.Runtime.Orleans.Signalling;

[NeuronAlias("runtime.session")]
public interface ISessionSynapses
{
    [Interleaves]
    Task<string> PrepareSubscription(NeuronId source, string[] aliases);

    Task CommitSubscription(string ticket);

    Task Unsubscribe(NeuronId source);

    [Interleaves]
    Task<SessionBatch?> Next(long acked, CancellationToken cancellationToken);

    Task End();
}

public static class SessionSynapses
{
    public const string NeuronType = "runtime.session";

    public static async Task Subscribe(this ISessionSynapses session, NeuronId source, string[] aliases)
    {
        ArgumentNullException.ThrowIfNull(session);
        var ticket = await session.PrepareSubscription(source, aliases).ConfigureAwait(true);
        await session.CommitSubscription(ticket).ConfigureAwait(true);
    }

    public static NeuronId For(BrainId brain, string session) => new(brain, NeuronType, session);
}
