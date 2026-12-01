using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Storage;
using Microsoft.Extensions.Options;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Synapses;

/// <summary>
/// <see cref="IHeldSynapses"/> over the brain's log. Each stream's cursor is a <c>subscriptions</c> record of its own subscriber
/// (<see cref="JournalId"/>), written under <see cref="OwnerPrefix"/> so no neuron host loads it: the journal pins retention for it
/// like for any subscriber, and a nudge for it wakes its readers (<see cref="Wake"/>) instead of activating a neuron. A reader renews the cursor's liveness as it reads,
/// at least every half <see cref="RetentionOptions.StaleCursorAfter"/>, so only a subscriber that stopped reading stops pinning.
/// </summary>
internal sealed class HeldSynapses(BrainLogs logs, AccessGate gate, IAdmission admission, TimeProvider time, IOptions<RetentionOptions> retention)
    : IHeldSynapses
{
    internal const string OwnerPrefix = "synapse.held/";
    private const int HashBytes = 8;
    private static readonly SearchValues<char> LowerHex = SearchValues.Create("0123456789abcdef");

    private readonly ConcurrentDictionary<NeuronId, TaskCompletionSource> _arrivals = new();
    private long _retries;

    /// <summary>Record writes that found the cursor changed since they read it and read again.</summary>
    internal long Retries => Interlocked.Read(ref _retries);

    /// <summary>Runs before each cursor write; facts use it to change the record between the read and the write.</summary>
    internal Func<NeuronId, Task>? BeforeWrite { get; set; }

    private TimeSpan RenewEvery => retention.Value.StaleCursorAfter / 2;

    public async Task Hold(HeldStream stream, long from, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var aliases = Named(stream.Aliases);
        var log = await logs.For(stream.Subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        var now = time.GetUtcNow();
        Position? start = null;
        if (Of(log, JournalId(stream)).Of(stream.Source) is null)
        {
            var floor = (await log.BrainSignals(log.Last.Value, 1, ct).ConfigureAwait(false)).Floor;
            start = Resume(log, stream, floor) ?? (from > 0 ? new Position(from) : log.Last);
        }
        await Change(log, stream, held =>
        {
            if (held.Of(stream.Source) is { } kept) { return held.Renew(kept, now); }
            return stream.Source is { } publisher
                ? held.Add(publisher, aliases, start ?? log.Last, now, exact: true)
                : held.AddBrainWide(aliases, start ?? log.Last, now, exact: true);
        }, ct).ConfigureAwait(false);
    }

    public async Task<HeldPage> Read(HeldStream stream, long after, int limit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var subscriber = stream.Subscriber;
        var log = await logs.For(subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        var synapse = Of(log, JournalId(stream)).Of(stream.Source)
            ?? throw new InvalidOperationException($"{subscriber} holds no stream of {string.Join(", ", stream.Aliases)}.");
        var from = Math.Max(after, synapse.Cursor.Value);
        var slice = await log.BrainSignals(from, limit, ct).ConfigureAwait(false);
        var now = time.GetUtcNow();
        if (now - synapse.At >= RenewEvery)
        {
            await Change(log, stream, held => held.Of(stream.Source) is { } live ? held.Renew(live, now) : held, ct).ConfigureAwait(false);
        }
        // Hearing is asked once per publisher and alias in a page, never across pages: a grant revoked while a reader streams
        // stops the next page, at the cost of one gate check and one interleaved AdmitSynapse call per publisher per page.
        var typeOf = TypeOf(log);
        var heard = new Dictionary<(string, string), bool>();
        var signals = new List<HeldSignal>();
        foreach (var item in slice.Held)
        {
            if (!NeuronId.TryParse(item.Publisher, out var publisher) || publisher == subscriber) { continue; }
            var alias = item.Payload.Type;
            if (!synapse.Wants(subscriber, publisher, alias, typeOf)) { continue; }
            if (!heard.TryGetValue((item.Publisher, alias), out var hears))
            {
                heard[(item.Publisher, alias)] = hears = await Hears(subscriber, publisher, alias, ct).ConfigureAwait(false);
            }
            if (hears) { signals.Add(new HeldSignal(item.Position, publisher, alias, item.Payload.Json)); }
        }
        var read = slice.Held.Length == 0 ? Math.Max(from, slice.Last) : slice.Held[^1].Position;
        return new HeldPage(synapse.Cursor.Value, from, slice.Floor, read, slice.Held.Length == limit, signals);
    }

    public async Task Advance(HeldStream stream, long position, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var log = await logs.For(stream.Subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        var to = new Position(Math.Min(position, log.Last.Value));
        await Change(log, stream, held => held.Of(stream.Source) is { } synapse && to.Value > synapse.Cursor.Value
            ? held.Advance(synapse, to, time.GetUtcNow()) : held, ct).ConfigureAwait(false);
    }

    public async Task Arrival(HeldStream stream, long after, TimeSpan wait, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var arrived = _arrivals.GetOrAdd(JournalId(stream), _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var log = await logs.For(stream.Subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        if (log.Last.Value > after) { return; }
        try { await arrived.Task.WaitAsync(wait, time, ct).ConfigureAwait(false); }
        catch (TimeoutException) { }
    }

    // Every stream held here, from the log's subscription index, so it lists one held before a restart or from another silo; a row
    // is named by the stream's subscriber (the script), not the journal record that keeps its cursor.
    public async Task<IReadOnlyList<HeldSynapseSummary>> List(BrainId brain, CancellationToken ct = default)
    {
        var log = await logs.For(brain.Value).WaitAsync(ct).ConfigureAwait(false);
        var head = log.Last.Value;
        var now = time.GetUtcNow();
        var staleAfter = retention.Value.StaleCursorAfter;
        return [.. log.Subscriptions.All
            .Where(held => IsHeld(log, held.Subscriber))
            .Select(held => (Held: held, Owner: StreamOwner(held.Subscriber)))
            .Where(static stream => stream.Owner is not null)
            .OrderBy(static stream => stream.Held.Subscriber.ToString(), StringComparer.Ordinal)
            .SelectMany(stream => stream.Held.Entries.Select(entry => new HeldSynapseSummary(
                Subscriber: stream.Owner!.Value,
                Source: entry.Source,
                Aliases: entry.Aliases.ToArray(),
                Cursor: entry.Cursor.Value,
                StreamHead: head,
                LastActiveAt: entry.At,
                Status: now - entry.At <= staleAfter ? "active" : "stale")))];
    }

    public async Task Release(NeuronId subscriber, CancellationToken ct = default)
    {
        var log = await logs.For(subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        // Every stream of the subscriber, and its record from before streams had cursors of their own.
        NeuronId[] records = [.. StreamsOf(log, subscriber).Select(held => held.Subscriber), subscriber];
        foreach (var record in records)
        {
            if (_arrivals.TryRemove(record, out var arrived)) { arrived.TrySetResult(); }
            await Change(log, record, subscriber, held => held.Entries.IsEmpty ? held : Subscriptions.None(record), ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The subscriber the journal keeps <paramref name="stream"/>'s cursor under: the stream's subscriber with its source and alias
    /// set folded into the key, so each stream is its own subscriber record and pins, wakes and advances on its own.
    /// </summary>
    internal static NeuronId JournalId(HeldStream stream)
    {
        var shape = string.Join('\n', [stream.Source?.ToString() ?? "*", .. Named(stream.Aliases)]);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(shape)).AsSpan(0, HashBytes));
        return new NeuronId(stream.Subscriber.Brain, stream.Subscriber.Type, $"{stream.Subscriber.Key}#{hash}");
    }

    // The subscriber a stream record keeps the cursor of: the exact inverse of JournalId (its key, '#' and HashBytes of lower-case
    // hex, as Convert.ToHexStringLower writes them); null for a record from before streams had cursors of their own.
    private static NeuronId? StreamOwner(NeuronId record)
    {
        var hash = record.Key.LastIndexOf('#');
        return hash > 0 && record.Key.Length - hash - 1 == HashBytes * 2 && !record.Key.AsSpan(hash + 1).ContainsAnyExcept(LowerHex)
            ? new NeuronId(record.Brain, record.Type, record.Key[..hash]) : null;
    }

    // Where a new stream starts: the subscriber's position, the lowest cursor among its other streams and its own record from before
    // streams had cursors of their own. A stream with another alias set or publisher so continues where the subscriber stopped; a
    // cursor whose history was trimmed is passed over, so a new stream never starts behind the floor.
    private static Position? Resume(BrainLog log, HeldStream stream, long floor)
    {
        var subscriber = stream.Subscriber;
        var self = JournalId(stream);
        var siblings = StreamsOf(log, subscriber).Where(held => held.Subscriber != self);
        var cursors = siblings.Append(Of(log, subscriber))
            .SelectMany(held => held.Entries)
            .Where(entry => entry.Cursor.Value >= floor)
            .Select(entry => entry.Cursor.Value)
            .ToArray();
        return cursors.Length == 0 ? null : new Position(cursors.Min());
    }

    // The stream records of a subscriber: the held records whose StreamOwner it is.
    private static IEnumerable<Subscriptions> StreamsOf(BrainLog log, NeuronId subscriber)
        => log.Subscriptions.All.Where(held => StreamOwner(held.Subscriber) == subscriber && IsHeld(log, held.Subscriber));

    private static ImmutableSortedSet<string> Named(IReadOnlyCollection<string> aliases)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        var named = ImmutableSortedSet.CreateRange(StringComparer.Ordinal, aliases.Where(alias => !string.IsNullOrWhiteSpace(alias)));
        return named.IsEmpty ? throw new ArgumentException("A held stream names at least one signal alias.", nameof(aliases)) : named;
    }

    /// <summary>Wakes the readers of the stream <paramref name="subscriber"/> keeps (<see cref="JournalId"/>) when it is held here; false for any other subscriber.</summary>
    internal bool Wake(NeuronId subscriber)
    {
        if (logs.TryOpen(subscriber.Brain.Value) is not { } log || !IsHeld(log, subscriber)) { return false; }
        if (_arrivals.TryRemove(subscriber, out var arrived)) { arrived.TrySetResult(); }
        return true;
    }

    // The synapse's aliases decided whether the subscriber wants the signal; here the reading caller and the publisher decide.
    private async Task<bool> Hears(NeuronId subscriber, NeuronId publisher, string alias, CancellationToken ct)
    {
        try
        {
            await gate.AdmitHearing(publisher, ct).ConfigureAwait(false);
            await admission.Admit(subscriber, publisher, [alias], ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception refused) when (refused is UnauthorizedAccessException or BindingException) { return false; }
    }

    private static string Owner(NeuronId subscriber) => OwnerPrefix + subscriber;

    private static bool IsHeld(BrainLog log, NeuronId subscriber)
        => log.Subscriptions.OwnerOf(subscriber)?.StartsWith(OwnerPrefix, StringComparison.Ordinal) == true;

    private static Subscriptions Of(BrainLog log, NeuronId subscriber)
        => Subscriptions.Decode(subscriber, log.Record(Owner(subscriber), Subscriptions.RecordName)?.Bytes ?? ReadOnlyMemory<byte>.Empty);

    private static Func<string, Type?> TypeOf(BrainLog log) => alias => log.Payloads.Types.TryResolve(alias, out var type) ? type : null;

    // Read, change and write the stream's record; a concurrent writer (another reader of the same stream) makes it read again.
    private Task Change(BrainLog log, HeldStream stream, Func<Subscriptions, Subscriptions> change, CancellationToken ct)
        => Change(log, JournalId(stream), stream.Subscriber, change, ct);

    // Read, change and write the record kept under subscriber; owner is the subscriber facts see in BeforeWrite.
    private async Task Change(BrainLog log, NeuronId subscriber, NeuronId owner, Func<Subscriptions, Subscriptions> change, CancellationToken ct)
    {
        while (true)
        {
            var record = log.Record(Owner(subscriber), Subscriptions.RecordName);
            var held = Subscriptions.Decode(subscriber, record?.Bytes ?? ReadOnlyMemory<byte>.Empty);
            var changed = change(held);
            if (ReferenceEquals(changed, held)) { return; }
            var write = new RecordWrite(Subscriptions.RecordName, StateChange.Write, changed.Encode(), record?.Version);
            if (BeforeWrite is { } before) { await before(owner).ConfigureAwait(false); }
            try
            {
                await log.Append(Owner(subscriber), null, write, "", [], ct).ConfigureAwait(false);
                return;
            }
            catch (Exception stale) when (stale is StaleVersionException or InconsistentStateException) { Interlocked.Increment(ref _retries); }
        }
    }
}
