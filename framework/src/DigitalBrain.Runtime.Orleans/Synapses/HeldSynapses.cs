using System.Collections.Concurrent;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Storage;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Synapses;

/// <summary>
/// <see cref="IHeldSynapses"/> over the brain's log. The cursor is the subscriber's <c>subscriptions</c> record, written under
/// <see cref="OwnerPrefix"/> so no neuron host loads it: the journal pins retention for it like for any subscriber, and a nudge
/// for it wakes its readers (<see cref="Wake"/>) instead of activating a neuron.
/// </summary>
internal sealed class HeldSynapses(BrainLogs logs, AccessGate gate, IAdmission admission, TimeProvider time) : IHeldSynapses
{
    internal const string OwnerPrefix = "synapse.held/";

    private readonly ConcurrentDictionary<NeuronId, TaskCompletionSource> _arrivals = new();

    public async Task Hold(NeuronId subscriber, IReadOnlyCollection<string> aliases, long from, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        var log = await logs.For(subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        await Change(log, subscriber, held => held.AddBrainWide(aliases, from > 0 ? new Position(from) : log.Last, time.GetUtcNow(), exact: true), ct)
            .ConfigureAwait(false);
    }

    public async Task<HeldPage> Read(NeuronId subscriber, long after, int limit, CancellationToken ct = default)
    {
        var log = await logs.For(subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        var synapse = Of(log, subscriber).Of(null) ?? throw new InvalidOperationException($"{subscriber} holds no synapse.");
        var from = Math.Max(after, synapse.Cursor.Value);
        var slice = await log.BrainSignals(from, limit, ct).ConfigureAwait(false);
        var heard = new Dictionary<(string, string), bool>();
        var signals = new List<HeldSignal>();
        foreach (var item in slice.Held)
        {
            if (!NeuronId.TryParse(item.Publisher, out var publisher) || publisher == subscriber) { continue; }
            var alias = item.Payload.Type;
            if (!synapse.Wants(subscriber, publisher, alias, TypeOf(log))) { continue; }
            if (!heard.TryGetValue((item.Publisher, alias), out var hears))
            {
                heard[(item.Publisher, alias)] = hears = await Hears(subscriber, publisher, alias, ct).ConfigureAwait(false);
            }
            if (hears) { signals.Add(new HeldSignal(item.Position, publisher, alias, item.Payload.Json)); }
        }
        var read = slice.Held.Length == 0 ? Math.Max(from, slice.Last) : slice.Held[^1].Position;
        return new HeldPage(synapse.Cursor.Value, from, slice.Floor, read, slice.Held.Length == limit, signals);
    }

    public async Task Advance(NeuronId subscriber, long position, CancellationToken ct = default)
    {
        var log = await logs.For(subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        var to = new Position(Math.Min(position, log.Last.Value));
        await Change(log, subscriber, held => held.Of(null) is { } synapse && to.Value > synapse.Cursor.Value
            ? held.Advance(synapse, to, time.GetUtcNow()) : held, ct).ConfigureAwait(false);
    }

    public async Task Arrival(NeuronId subscriber, long after, TimeSpan wait, CancellationToken ct = default)
    {
        var arrived = _arrivals.GetOrAdd(subscriber, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var log = await logs.For(subscriber.Brain.Value).WaitAsync(ct).ConfigureAwait(false);
        if (log.Last.Value > after) { return; }
        try { await arrived.Task.WaitAsync(wait, time, ct).ConfigureAwait(false); }
        catch (TimeoutException) { }
    }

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
    private static async Task Change(BrainLog log, NeuronId subscriber, Func<Subscriptions, Subscriptions> change, CancellationToken ct)
    {
        while (true)
        {
            var record = log.Record(Owner(subscriber), Subscriptions.RecordName);
            var held = Subscriptions.Decode(subscriber, record?.Bytes ?? ReadOnlyMemory<byte>.Empty);
            var changed = change(held);
            if (ReferenceEquals(changed, held)) { return; }
            var write = new RecordWrite(Subscriptions.RecordName, StateChange.Write, changed.Encode(), record?.Version);
            try
            {
                await log.Append(Owner(subscriber), null, write, "", [], ct).ConfigureAwait(false);
                return;
            }
            catch (Exception stale) when (stale is StaleVersionException or InconsistentStateException) { }
        }
    }
}
