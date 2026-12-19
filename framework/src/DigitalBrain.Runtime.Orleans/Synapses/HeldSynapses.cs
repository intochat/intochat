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

internal sealed class HeldSynapses(
    OrleansBrainCoordinator coordinator,
    AccessGate gate,
    IAdmission admission,
    TimeProvider time,
    IOptions<RetentionOptions> retention)
    : IHeldSynapses
{
    internal const string OwnerPrefix = "synapse.held/";
    private const int HashBytes = 8;
    private static readonly SearchValues<char> LowerHex = SearchValues.Create("0123456789abcdef");

    private readonly ConcurrentDictionary<NeuronId, TaskCompletionSource> _arrivals = new();
    private long _retries;

    internal long Retries => Interlocked.Read(ref _retries);
    internal Func<NeuronId, Task>? BeforeWrite { get; set; }
    private TimeSpan RenewEvery => retention.Value.StaleCursorAfter / 2;

    public async Task Hold(HeldStream stream, long from, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var aliases = Named(stream.Aliases);
        var journal = coordinator.For(stream.Subscriber.Brain.Value);
        await journal.EnsureLoadedAsync(ct).ConfigureAwait(false);
        var now = time.GetUtcNow();
        Position? start = null;
        var existing = await LoadSubscriptionsAsync(journal, JournalId(stream), ct).ConfigureAwait(false);
        if (existing.Of(stream.Source) is null)
        {
            var slice = await journal.ReadStoredBrainSliceAsync(journal.Last.Value, 1, ct).ConfigureAwait(false);
            start = (await ResumeAsync(journal, stream, slice.Floor, ct).ConfigureAwait(false))
                ?? (from > 0 ? new Position(from) : journal.Last);
        }

        await ChangeAsync(journal, stream, held =>
        {
            if (held.Of(stream.Source) is { } kept) { return held.Renew(kept, now); }
            return stream.Source is { } publisher
                ? held.Add(publisher, aliases, start ?? journal.Last, now, exact: true)
                : held.AddBrainWide(aliases, start ?? journal.Last, now, exact: true);
        }, ct).ConfigureAwait(false);
    }

    public async Task<HeldPage> Read(HeldStream stream, long after, int limit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var subscriber = stream.Subscriber;
        var journal = coordinator.For(subscriber.Brain.Value);
        var subs = await LoadSubscriptionsAsync(journal, JournalId(stream), ct).ConfigureAwait(false);
        var synapse = subs.Of(stream.Source)
            ?? throw new InvalidOperationException($"{subscriber} holds no stream of {string.Join(", ", stream.Aliases)}.");
        var from = Math.Max(after, synapse.Cursor.Value);
        var slice = await journal.ReadStoredBrainSliceAsync(from, limit, ct).ConfigureAwait(false);
        await RenewIfDueAsync(journal, stream, synapse, ct).ConfigureAwait(false);
        var signals = await CollectHeardSignalsAsync(journal, synapse, subscriber, slice.Held, ct).ConfigureAwait(false);
        var read = slice.Held.Length == 0 ? Math.Max(from, slice.Last) : slice.Held[^1].Position;
        return new HeldPage(synapse.Cursor.Value, from, slice.Floor, read, slice.Held.Length == limit, signals);
    }

    private async Task RenewIfDueAsync(OrleansBrainJournal journal, HeldStream stream, Subscription synapse, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (now - synapse.At >= RenewEvery)
        {
            await ChangeAsync(journal, stream, held => held.Of(stream.Source) is { } live ? held.Renew(live, now) : held, ct).ConfigureAwait(false);
        }
    }

    private async Task<List<HeldSignal>> CollectHeardSignalsAsync(
        OrleansBrainJournal journal, Subscription synapse, NeuronId subscriber, StoredSignal[] held, CancellationToken ct)
    {
        var typeOf = TypeOf(journal);
        var heard = new Dictionary<(string, string), bool>();
        var signals = new List<HeldSignal>();
        foreach (var item in held)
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
        return signals;
    }

    public async Task Advance(HeldStream stream, long position, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var journal = coordinator.For(stream.Subscriber.Brain.Value);
        await journal.EnsureLoadedAsync(ct).ConfigureAwait(false);
        var to = new Position(Math.Min(position, journal.Last.Value));
        await ChangeAsync(journal, stream, held => held.Of(stream.Source) is { } synapse && to.Value > synapse.Cursor.Value
            ? held.Advance(synapse, to, time.GetUtcNow()) : held, ct).ConfigureAwait(false);
    }

    public async Task Arrival(HeldStream stream, long after, TimeSpan wait, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var arrived = _arrivals.GetOrAdd(JournalId(stream), _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var journal = coordinator.For(stream.Subscriber.Brain.Value);
        await journal.EnsureLoadedAsync(ct).ConfigureAwait(false);
        if (journal.Last.Value > after) { return; }
        try { await arrived.Task.WaitAsync(wait, time, ct).ConfigureAwait(false); }
        catch (TimeoutException ex) { _ = ex; }
    }

    public async Task<IReadOnlyList<HeldSynapseSummary>> List(BrainId brain, CancellationToken ct = default)
    {
        var journal = coordinator.For(brain.Value);
        await journal.EnsureLoadedAsync(ct).ConfigureAwait(false);
        var head = journal.Last.Value;
        var now = time.GetUtcNow();
        var staleAfter = retention.Value.StaleCursorAfter;
        return [.. journal.Subscriptions.All
            .Where(held => IsHeld(journal, held.Subscriber))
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
        var journal = coordinator.For(subscriber.Brain.Value);
        await journal.EnsureLoadedAsync(ct).ConfigureAwait(false);
        NeuronId[] records = [.. StreamsOf(journal, subscriber).Select(held => held.Subscriber), subscriber];
        foreach (var record in records)
        {
            if (_arrivals.TryRemove(record, out var arrived)) { _ = arrived.TrySetResult(); }
            await ChangeAsync(journal, record, subscriber, held => held.Entries.IsEmpty ? held : Subscriptions.None(record), ct).ConfigureAwait(false);
        }
    }

    internal static NeuronId JournalId(HeldStream stream)
    {
        var shape = string.Join('\n', [stream.Source?.ToString() ?? "*", .. Named(stream.Aliases)]);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(shape)).AsSpan(0, HashBytes));
        return new NeuronId(stream.Subscriber.Brain, stream.Subscriber.Type, $"{stream.Subscriber.Key}#{hash}");
    }

    private static NeuronId? StreamOwner(NeuronId record)
    {
        var hash = record.Key.LastIndexOf('#');
        return hash > 0 && record.Key.Length - hash - 1 == HashBytes * 2 && !record.Key.AsSpan(hash + 1).ContainsAnyExcept(LowerHex)
            ? new NeuronId(record.Brain, record.Type, record.Key[..hash]) : null;
    }

    private static async Task<Position?> ResumeAsync(OrleansBrainJournal journal, HeldStream stream, long floor, CancellationToken ct)
    {
        var subscriber = stream.Subscriber;
        var self = JournalId(stream);
        var siblings = StreamsOf(journal, subscriber).Where(held => held.Subscriber != self);
        var legacySelf = journal.Subscriptions.Of(subscriber);
        if (legacySelf is null)
        {
            var legacyRaw = await journal.ReadRawRecordAsync(Owner(subscriber), Subscriptions.RecordName, ct).ConfigureAwait(false);
            legacySelf = Subscriptions.Decode(subscriber, legacyRaw?.Bytes ?? ReadOnlyMemory<byte>.Empty);
        }
        var cursors = siblings.Append(legacySelf).SelectMany(held => held.Entries).Where(entry => entry.Cursor.Value >= floor).Select(entry => entry.Cursor.Value).ToArray();
        return cursors.Length == 0 ? null : new Position(cursors.Min());
    }

    private static IEnumerable<Subscriptions> StreamsOf(OrleansBrainJournal journal, NeuronId subscriber)
        => journal.Subscriptions.All.Where(held => StreamOwner(held.Subscriber) == subscriber && IsHeld(journal, held.Subscriber));

    private static ImmutableSortedSet<string> Named(IReadOnlyCollection<string> aliases)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        var named = ImmutableSortedSet.CreateRange(StringComparer.Ordinal, aliases.Where(alias => !string.IsNullOrWhiteSpace(alias)));
        return named.IsEmpty ? throw new ArgumentException("A held stream names at least one signal alias.", nameof(aliases)) : named;
    }

    internal bool Wake(NeuronId subscriber)
    {
        if (coordinator.TryOpen(subscriber.Brain.Value) is not { } journal || !IsHeld(journal, subscriber)) { return false; }
        if (_arrivals.TryRemove(subscriber, out var arrived)) { _ = arrived.TrySetResult(); }
        return true;
    }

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

    private static bool IsHeld(OrleansBrainJournal journal, NeuronId subscriber)
        => journal.Subscriptions.OwnerOf(subscriber)?.StartsWith(OwnerPrefix, StringComparison.Ordinal) == true;
    private static async Task<Subscriptions> LoadSubscriptionsAsync(OrleansBrainJournal journal, NeuronId subscriber, CancellationToken ct)
    {
        var raw = await journal.ReadRawRecordAsync(Owner(subscriber), Subscriptions.RecordName, ct).ConfigureAwait(false);
        return Subscriptions.Decode(subscriber, raw?.Bytes ?? ReadOnlyMemory<byte>.Empty);
    }
    private static Func<string, Type?> TypeOf(OrleansBrainJournal journal) => alias => journal.Payloads.Types.TryResolve(alias, out var type) ? type : null;
    private Task ChangeAsync(OrleansBrainJournal journal, HeldStream stream, Func<Subscriptions, Subscriptions> change, CancellationToken ct)
        => ChangeAsync(journal, JournalId(stream), stream.Subscriber, change, ct);
    private async Task ChangeAsync(OrleansBrainJournal journal, NeuronId subscriber, NeuronId owner, Func<Subscriptions, Subscriptions> change, CancellationToken ct)
    {
        while (true)
        {
            var raw = await journal.ReadRawRecordAsync(Owner(subscriber), Subscriptions.RecordName, ct).ConfigureAwait(false);
            var held = Subscriptions.Decode(subscriber, raw?.Bytes ?? ReadOnlyMemory<byte>.Empty);
            var changed = change(held);
            if (ReferenceEquals(changed, held)) { return; }
            var write = new RecordWrite(Subscriptions.RecordName, StateChange.Write, changed.Encode(), raw?.Version);
            if (BeforeWrite is { } before) { await before(owner).ConfigureAwait(false); }
            try { _ = await journal.AppendRawAsync(Owner(subscriber), null, write, "", [], ct).ConfigureAwait(false); return; }
            catch (Exception stale) when (stale is StaleVersionException or InconsistentStateException) { _ = Interlocked.Increment(ref _retries); }
        }
    }
}
