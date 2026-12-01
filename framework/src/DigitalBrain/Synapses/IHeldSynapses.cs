namespace DigitalBrain.Kernel;

/// <summary>
/// Synapses whose subscriber runs outside the brain and pulls its signals instead of being handed them. A held synapse is an
/// ordinary durable subscription: its cursor is kept in the journal beside every other subscriber's, so it pins the journal's
/// retention like theirs, and it is heard by the same rule (the stream's aliases, the publisher's <c>AdmitSynapse</c> for the
/// subscriber and the access gate for the reading caller). Like every subscription, an alias also hears the signals whose type
/// derives from its type. Each <see cref="HeldStream"/> of a subscriber has its own cursor, so streams a subscriber reads at the
/// same time never move each other's. The cursor moves only when the subscriber says it handled a signal; <see cref="Hold"/> and
/// every <see cref="Read"/> keep it live, so a subscriber that keeps reading pins its history even when nothing arrives.
/// </summary>
public interface IHeldSynapses
{
    /// <summary>
    /// Holds <paramref name="stream"/>. A new stream starts at the subscriber's position: the lowest cursor, still within the
    /// journal's history, of its other streams, so a stream with another alias set or publisher continues where the subscriber
    /// stopped; for a subscriber with none, after <paramref name="from"/>, or at the brain's present when it is 0. An existing
    /// stream keeps its cursor.
    /// </summary>
    Task Hold(HeldStream stream, long from, CancellationToken ct = default);

    /// <summary>
    /// The signals <paramref name="stream"/> hears after its cursor, or after <paramref name="after"/> when that is later, read by
    /// the current caller. A signal the caller or the subscriber may not hear is passed over.
    /// </summary>
    /// <exception cref="InvalidOperationException">The stream is not held.</exception>
    Task<HeldPage> Read(HeldStream stream, long after, int limit, CancellationToken ct = default);

    /// <summary>Moves the cursor of <paramref name="stream"/> to <paramref name="position"/>; an older position changes nothing.</summary>
    Task Advance(HeldStream stream, long position, CancellationToken ct = default);

    /// <summary>Completes when a signal <paramref name="stream"/> hears is appended after <paramref name="after"/>, or after <paramref name="wait"/>.</summary>
    Task Arrival(HeldStream stream, long after, TimeSpan wait, CancellationToken ct = default);

    /// <summary>Lists the held streams (e.g., C# scripts) this silo has seen in <paramref name="brain"/>, one row per stream.</summary>
    Task<IReadOnlyList<HeldSynapseSummary>> List(BrainId brain, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<HeldSynapseSummary>>([]);

    /// <summary>Releases all held synapses for <paramref name="subscriber"/> and stops tracking it.</summary>
    Task Release(NeuronId subscriber, CancellationToken ct = default)
        => Task.CompletedTask;
}

/// <summary>
/// One stream of a held subscriber: exactly <paramref name="Aliases"/>, from one <paramref name="Source"/> publisher or, when it
/// is null, from the whole brain. Two streams with the same subscriber, alias set and source are the same stream.
/// </summary>
public sealed record HeldStream(NeuronId Subscriber, IReadOnlyCollection<string> Aliases, NeuronId? Source = null);

/// <summary>Metadata for an active held stream (such as a running C# script's <c>On</c>) in a brain.</summary>
public sealed record HeldSynapseSummary(
    NeuronId Subscriber,
    NeuronId? Source,
    IReadOnlyList<string> Aliases,
    long Cursor,
    long StreamHead,
    DateTimeOffset LastActiveAt,
    string Status);

/// <summary>One held signal: its brain position, publisher, <c>[Signal]</c> alias and JSON payload as journaled.</summary>
public sealed record HeldSignal(long Position, NeuronId Publisher, string Alias, ReadOnlyMemory<byte> Json);

/// <summary>
/// A page of held signals. <paramref name="Read"/> is the last brain position the page looked at; <paramref name="More"/> is true
/// when the journal holds more after it. <see cref="Trimmed"/> is true when retention removed signals after the position read from.
/// </summary>
public sealed record HeldPage(long Cursor, long From, long Floor, long Read, bool More, IReadOnlyList<HeldSignal> Signals)
{
    /// <summary>Signals after <see cref="From"/> were removed before the subscriber read them.</summary>
    public bool Trimmed => Floor > From;
}
