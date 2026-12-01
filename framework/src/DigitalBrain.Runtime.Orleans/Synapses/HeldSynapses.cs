using System.Collections.Concurrent;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Storage;
using Microsoft.Extensions.Options;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Synapses;

/// <summary>
/// <see cref="IHeldSynapses"/> over the brain's log. The cursor is the subscriber's <c>subscriptions</c> record, written under
/// <see cref="OwnerPrefix"/> so no neuron host loads it: the journal pins retention for it like for any subscriber, and a nudge
/// for it wakes its readers (<see cref="Wake"/>) instead of activating a neuron. A reader renews the cursor's liveness as it reads,
/// at least every half <see cref="RetentionOptions.StaleCursorAfter"/>, so only a subscriber that stopped reading stops pinning.
/// </summary>
internal sealed class HeldSynapses(BrainLogs logs, AccessGate gate, IAdmission admission, TimeProvider time, IOptions<RetentionOptions> retention)
    : IHeldSynapses
{
    internal const string OwnerPrefix = "synapse.held/";

    private readonly ConcurrentDictionary<NeuronId, TaskCompletionSource> _arrivals = new();
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<NeuronId, byte>> _subscribers = new(StringComparer.Ordinal);
    private long _retries;

    /// <summary>Record writes that found the cursor changed since they read it and read again.</summary>
    internal long Retries => Interlocked.Read(ref _retries);

    /// <summary>Runs before each cursor write; facts use it to change the record between the read and the write.</summary>
    internal Func<NeuronId, Task>? BeforeWrite { get; set; }

    private TimeSpan RenewEvery => retention.Value.StaleCursorAfter / 2;

    public Task Hold(NeuronId subscriber, IReadOnlyCollection<string> aliases, long from, CancellationToken ct = default)
        => Hold(subscriber, aliases, from, source: null, ct);

    public async Task Hold(NeuronId subscriber, IReadOnlyCollection<string> aliases, long from, NeuronId? source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        TrackSubscriber(subscriber);
        var log = await logs.For(subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        var now = time.GetUtcNow();
        await Change(log, subscriber, held =>
        {
            var start = from > 0 ? new Position(from) : log.Last;
            var updated = source is { } publisher
                ? held.Add(publisher, aliases, start, now)
                : held.AddBrainWide(aliases, start, now, exact: false);
            return Resolve(updated, source) is { } synapse ? updated.Renew(synapse, now) : updated;
        }, ct).ConfigureAwait(false);
    }

    public Task<HeldPage> Read(NeuronId subscriber, long after, int limit, CancellationToken ct = default)
        => Read(subscriber, after, limit, source: null, aliases: null, ct);

    public async Task<HeldPage> Read(NeuronId subscriber, long after, int limit, NeuronId? source, IReadOnlyCollection<string>? aliases, CancellationToken ct = default)
    {
        TrackSubscriber(subscriber);
        var log = await logs.For(subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        var synapse = Resolve(Of(log, subscriber), source) ?? throw new InvalidOperationException($"{subscriber} holds no synapse.");
        var from = Math.Max(after, synapse.Cursor.Value);
        var slice = await log.BrainSignals(from, limit, ct).ConfigureAwait(false);
        var now = time.GetUtcNow();
        if (now - synapse.At >= RenewEvery)
        {
            await Change(log, subscriber, held => Resolve(held, source) is { } live ? held.Renew(live, now) : held, ct).ConfigureAwait(false);
        }
        // Hearing is asked once per publisher and alias in a page, never across pages: a grant revoked while a reader streams
        // stops the next page, at the cost of one gate check and one interleaved AdmitSynapse call per publisher per page.
        var typeOf = TypeOf(log);
        var heard = new Dictionary<(string, string), bool>();
        var signals = new List<HeldSignal>();
        foreach (var item in slice.Held)
        {
            if (!NeuronId.TryParse(item.Publisher, out var publisher) || publisher == subscriber) { continue; }
            if (source is { } filterSource && publisher != filterSource) { continue; }
            var alias = item.Payload.Type;
            if (!synapse.Wants(subscriber, publisher, alias, typeOf)) { continue; }
            if (aliases is { Count: > 0 } && !MatchesAliases(alias, aliases, typeOf)) { continue; }
            if (!heard.TryGetValue((item.Publisher, alias), out var hears))
            {
                heard[(item.Publisher, alias)] = hears = await Hears(subscriber, publisher, alias, ct).ConfigureAwait(false);
            }
            if (hears) { signals.Add(new HeldSignal(item.Position, publisher, alias, item.Payload.Json)); }
        }
        var read = slice.Held.Length == 0 ? Math.Max(from, slice.Last) : slice.Held[^1].Position;
        return new HeldPage(synapse.Cursor.Value, from, slice.Floor, read, slice.Held.Length == limit, signals);
    }

    public Task Advance(NeuronId subscriber, long position, CancellationToken ct = default)
        => Advance(subscriber, position, source: null, ct);

    public async Task Advance(NeuronId subscriber, long position, NeuronId? source, CancellationToken ct = default)
    {
        var log = await logs.For(subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        var to = new Position(Math.Min(position, log.Last.Value));
        await Change(log, subscriber, held => Resolve(held, source) is { } synapse && to.Value > synapse.Cursor.Value
            ? held.Advance(synapse, to, time.GetUtcNow()) : held, ct).ConfigureAwait(false);
    }

    private static Subscription? Resolve(Subscriptions held, NeuronId? source)
        => (source is { } publisher ? held.Of(publisher) : null) ?? held.Of(null);

    private static bool MatchesAliases(string alias, IReadOnlyCollection<string> wanted, Func<string, Type?> typeOf)
        => wanted.Contains(alias, StringComparer.Ordinal)
           || (typeOf(alias) is { } type && wanted.Any(candidate => typeOf(candidate)?.IsAssignableFrom(type) == true));

    public async Task Arrival(NeuronId subscriber, long after, TimeSpan wait, CancellationToken ct = default)
    {
        var arrived = _arrivals.GetOrAdd(subscriber, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var log = await logs.For(subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        if (log.Last.Value > after) { return; }
        try { await arrived.Task.WaitAsync(wait, time, ct).ConfigureAwait(false); }
        catch (TimeoutException) { }
    }

    public async Task<IReadOnlyList<HeldSynapseSummary>> List(BrainId brain, CancellationToken ct = default)
    {
        if (!_subscribers.TryGetValue(brain.Value, out var subscribers) || subscribers.IsEmpty)
        {
            return [];
        }

        var log = await logs.For(brain.Value).WaitAsync(ct).ConfigureAwait(false);
        var head = log.Last.Value;
        var now = time.GetUtcNow();
        var staleAfter = retention.Value.StaleCursorAfter;
        var results = new List<HeldSynapseSummary>();

        foreach (var subscriber in subscribers.Keys.OrderBy(static id => id.ToString(), StringComparer.Ordinal))
        {
            var held = Of(log, subscriber);
            foreach (var entry in held.Entries)
            {
                var status = (now - entry.At) <= staleAfter ? "active" : "stale";
                results.Add(new HeldSynapseSummary(
                    Subscriber: subscriber,
                    Source: entry.Source,
                    Aliases: entry.Aliases.ToArray(),
                    Cursor: entry.Cursor.Value,
                    StreamHead: head,
                    LastActiveAt: entry.At,
                    Status: status));
            }
        }

        return results;
    }

    public async Task Release(NeuronId subscriber, CancellationToken ct = default)
    {
        if (_subscribers.TryGetValue(subscriber.Brain.Value, out var subscribers))
        {
            subscribers.TryRemove(subscriber, out _);
        }

        if (_arrivals.TryRemove(subscriber, out var arrived))
        {
            arrived.TrySetResult();
        }

        var log = await logs.For(subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        await Change(log, subscriber, _ => Subscriptions.None(subscriber), ct).ConfigureAwait(false);
    }

    private void TrackSubscriber(NeuronId subscriber)
        => _subscribers.GetOrAdd(subscriber.Brain.Value, static _ => new ConcurrentDictionary<NeuronId, byte>())[subscriber] = 0;

    /// <summary>Wakes the readers of <paramref name="subscriber"/> when it is held here; false for any other subscriber.</summary>
    internal bool Wake(NeuronId subscriber)
    {
        if (logs.TryOpen(subscriber.Brain.Value)?.Subscriptions.OwnerOf(subscriber) is not { } owner
            || !owner.StartsWith(OwnerPrefix, StringComparison.Ordinal)) { return false; }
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

    private static Subscriptions Of(BrainLog log, NeuronId subscriber)
        => Subscriptions.Decode(subscriber, log.Record(Owner(subscriber), Subscriptions.RecordName)?.Bytes ?? ReadOnlyMemory<byte>.Empty);

    private static Func<string, Type?> TypeOf(BrainLog log) => alias => log.Payloads.Types.TryResolve(alias, out var type) ? type : null;

    // Read, change and write the record; a concurrent writer (another reader of the same subscriber) makes it read again.
    private async Task Change(BrainLog log, NeuronId subscriber, Func<Subscriptions, Subscriptions> change, CancellationToken ct)
    {
        while (true)
        {
            var record = log.Record(Owner(subscriber), Subscriptions.RecordName);
            var held = Subscriptions.Decode(subscriber, record?.Bytes ?? ReadOnlyMemory<byte>.Empty);
            var changed = change(held);
            if (ReferenceEquals(changed, held)) { return; }
            var write = new RecordWrite(Subscriptions.RecordName, StateChange.Write, changed.Encode(), record?.Version);
            if (BeforeWrite is { } before) { await before(subscriber).ConfigureAwait(false); }
            try
            {
                await log.Append(Owner(subscriber), null, write, "", [], ct).ConfigureAwait(false);
                return;
            }
            catch (Exception stale) when (stale is StaleVersionException or InconsistentStateException) { Interlocked.Increment(ref _retries); }
        }
    }
}
