namespace DigitalBrain.Kernel;

/// <summary>
/// Synapses, brain-wide or on one publisher, whose subscriber runs outside the brain and pulls its signals instead of being handed them. A held synapse
/// is an ordinary durable subscription: its cursor is kept in the journal beside every other subscriber's, so it pins the journal's
/// retention like theirs, and it is heard by the same rule (the synapse's aliases, the publisher's <c>AdmitSynapse</c> for the
/// subscriber and the access gate for the reading caller). Like every subscription, an alias also hears the signals whose type
/// derives from its type. The cursor moves only when the subscriber says it handled a signal; <see cref="Hold"/> and every
/// <see cref="Read"/> keep it live, so a subscriber that keeps reading pins its history even when nothing arrives.
/// </summary>
public interface IHeldSynapses
{
    /// <summary>
    /// Holds the synapse of <paramref name="subscriber"/> on <paramref name="source"/> (brain-wide when null) for exactly
    /// <paramref name="aliases"/>: holding again replaces its aliases. A new synapse starts after <paramref name="from"/>, or at the
    /// brain's present when it is 0; an existing one keeps its cursor. A subscriber's brain-wide synapse already hears every
    /// publisher, so a synapse on <paramref name="source"/> keeps only the aliases the brain-wide one does not hold: when that leaves
    /// none, the subscriber holds no synapse on <paramref name="source"/> and <see cref="Read"/> on it throws. Give a follow that must
    /// keep its own cursor beside a brain-wide one its own subscriber.
    /// </summary>
    Task Hold(NeuronId subscriber, IReadOnlyCollection<string> aliases, long from, NeuronId? source, CancellationToken ct = default);

    /// <summary>
    /// The signals the synapse of <paramref name="subscriber"/> on <paramref name="source"/> hears after its cursor, or after
    /// <paramref name="after"/> when that is later, read by the current caller. A signal the caller or the subscriber may not hear is
    /// passed over.
    /// </summary>
    /// <exception cref="InvalidOperationException">The subscriber holds no synapse on <paramref name="source"/>.</exception>
    Task<HeldPage> Read(NeuronId subscriber, long after, int limit, NeuronId? source, CancellationToken ct = default);

    /// <summary>Moves the cursor of the synapse of <paramref name="subscriber"/> on <paramref name="source"/> to <paramref name="position"/>; an older position changes nothing.</summary>
    Task Advance(NeuronId subscriber, long position, NeuronId? source, CancellationToken ct = default);

    /// <summary>Completes when a signal the synapse hears is appended after <paramref name="after"/>, or after <paramref name="wait"/>.</summary>
    Task Arrival(NeuronId subscriber, long after, TimeSpan wait, CancellationToken ct = default);

    /// <summary>Lists active held synapses (e.g., C# scripts) currently registered in <paramref name="brain"/>.</summary>
    Task<IReadOnlyList<HeldSynapseSummary>> List(BrainId brain, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<HeldSynapseSummary>>([]);

    /// <summary>Releases all held synapses for <paramref name="subscriber"/> and stops tracking it.</summary>
    Task Release(NeuronId subscriber, CancellationToken ct = default)
        => Task.CompletedTask;
}

/// <summary>Metadata for an active held synapse (such as a running C# script) in a brain.</summary>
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
