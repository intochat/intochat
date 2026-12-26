using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
namespace IntoChat.Sdk.Sandbox;

public interface IHeldSynapses
{
    Task Hold(HeldStream stream, long from, CancellationToken ct = default);

    Task<HeldPage> Read(HeldStream stream, long after, int limit, CancellationToken ct = default);

    Task Advance(HeldStream stream, long position, CancellationToken ct = default);

    Task Arrival(HeldStream stream, long after, TimeSpan wait, CancellationToken ct = default);

    Task<IReadOnlyList<HeldSynapseSummary>> List(BrainId brain, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<HeldSynapseSummary>>([]);

    Task Release(NeuronId subscriber, CancellationToken ct = default)
        => Task.CompletedTask;
}

public sealed record HeldStream(NeuronId Subscriber, IReadOnlyCollection<string> Aliases, NeuronId? Source = null);

public sealed record HeldSynapseSummary(
    NeuronId Subscriber,
    NeuronId? Source,
    IReadOnlyList<string> Aliases,
    long Cursor,
    long StreamHead,
    DateTimeOffset LastActiveAt,
    string Status);

public sealed record HeldSignal(long Position, NeuronId Publisher, string Alias, ReadOnlyMemory<byte> Json);

public sealed record HeldPage(long Cursor, long From, long Floor, long Read, bool More, IReadOnlyList<HeldSignal> Signals)
{
    public bool Trimmed => Floor > From;
}
