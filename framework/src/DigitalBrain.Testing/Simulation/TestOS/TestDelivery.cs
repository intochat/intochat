using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Units;

namespace DigitalBrain.Testing;

internal sealed partial class SynapseRegistry : INudge
{
    internal const string BrainWide = "*";

    private readonly TestOS _os;
    private readonly ConcurrentDictionary<BrainId, Fanout> _fanouts = new();
    private readonly ConcurrentDictionary<NeuronId, Delivery> _deliveries = new();
    private readonly DeliveryCounters _counters;

    public SynapseRegistry(TestOS os)
    {
        _os = os;
        _counters = new DeliveryCounters((_, _, _, error) => _os.Fail(error));
    }

    public long DuplicatesDropped => _counters.DuplicatesDropped;

    public IAdmission Admission => new TestAdmission(_os);

    internal static NeuronId BrainWideOf(BrainId brain) => new(brain, BrainWide, BrainWide);

    public Delivery For(NeuronId subscriber)
        => _deliveries.GetOrAdd(subscriber, CreateDelivery);

    public Fanout FanoutFor(BrainId brain)
        => _fanouts.GetOrAdd(brain, b => new Fanout(
            _os.Journal(b).MemoryJournal,
            this,
            alias => _os.TypeOf(alias),
            (pub, signals) =>
            {
                if (_os.TakePublishFault(pub)) { throw new InvalidOperationException("FailNextPublishAfterAppend"); }
                _os.Listeners.Offered(pub, signals);
            },
            _os.DeclarativeReacts,
            _os.ClassOf,
            b));

    public ISignalNudge NudgeFor(BrainId brain) => FanoutFor(brain);

    public void Nudge(NeuronId subscriber, Position upTo)
    {
        var view = _os.Journal(subscriber.Brain).MemoryJournal;
        var subs = view.Subscriptions.All.FirstOrDefault(s => s.Subscriber == subscriber);
        var isBrainWide = subs?.Entries.Exists(e => e.IsBrainWide) == true;
        var isDeclarative = _os.DeclarativeReacts.IsDeclarativeSubscriber(subscriber);
        if (!isBrainWide && !isDeclarative && !_os.IsActive(subscriber)) { return; }
        var delivering = DeliveryCaller.Of(TestCallerAmbient.Instance.Current, subscriber.Brain);
        _ = _os.Track(NudgeCoreAsync(subscriber, upTo, delivering));
    }

    public async Task Ensure(TestNeuronHost subscriber, NeuronId from, Type[] signals)
    {
        ValidateEnsure(subscriber, from, signals);
        var source = await _os.HostAsync(from).ConfigureAwait(false);
        var request = new SynapseRequest(subscriber.Id, [.. signals]);
        await _os.Track(source.Turn(interleave: false, async neuron =>
        {
            await NeuronAttachment.Admit(neuron, request).ConfigureAwait(false);
            return 0;
        })).ConfigureAwait(false);
        var aliases = signals.Select(SignalAliases.Of).ToArray();
        await For(subscriber.Id).Ensure(from, aliases, _os.Clock.GetUtcNow()).ConfigureAwait(false);
    }

    public async Task EnsureBrainWide(NeuronId subscriber, Type[] signals, bool exact = false, IReadOnlyList<string>? aliases = null)
    {
        var stringAliases = (aliases ?? []).Concat(signals.Select(SignalAliases.Of)).Distinct(StringComparer.Ordinal).ToArray();
        await For(subscriber).EnsureBrainWide(stringAliases, _os.Clock.GetUtcNow(), exact).ConfigureAwait(false);
    }

    public async Task EnsureBrainWide(TestNeuronHost subscriber, Type[] signals, bool exact = false, IReadOnlyList<string>? aliases = null)
    {
        if (subscriber.Class.IsDefined(typeof(StatelessNeuronAttribute), false))
        {
            throw new InvalidOperationException($"{subscriber.Class.FullName} is a [StatelessNeuron] and holds no synapses.");
        }
        await EnsureBrainWide(subscriber.Id, signals, exact, aliases).ConfigureAwait(false);
    }

    public async Task Remove(NeuronId subscriber, NeuronId from)
    {
        var d = For(subscriber);
        if (from.Key == BrainWide) { await d.RemoveBrainWide().ConfigureAwait(false); }
        else { await d.Remove(from).ConfigureAwait(false); }
    }

    public void Activated(TestNeuronHost host)
        => _ = _os.Track(Task.Run(async () => await For(host.Id).CatchUp().ConfigureAwait(false)));

    public void RemoveSubscriber(NeuronId subscriber)
    {
        if (_deliveries.TryRemove(subscriber, out var delivery)) { delivery.Dispose(); }
    }

    public void Appended(NeuronId publisher, IReadOnlyList<JournaledSignal> written)
    {
        if (_os.TakePublishFault(publisher)) { return; }
        _os.Listeners.Appended(publisher, written);
        var view = _os.Journal(publisher.Brain).MemoryJournal;
        FanoutFor(publisher.Brain).Appended(publisher, [.. written.Select(s => SignalAliases.Of(s.Signal))], view.Last);
    }

    public static void Committed(NeuronId id) { _ = id; }

    private async Task NudgeCoreAsync(NeuronId subscriber, Position upTo, Access.Caller? delivering)
    {
        if (await _os.TryHostAsync(subscriber).ConfigureAwait(false) is null) { return; }
        var delivery = For(subscriber);
        var copies = _os.Options.DuplicateDelivery ? 2 : 1;
        for (var i = 0; i < copies; i++)
        {
            _ = _os.Track(Task.Run(async () =>
            {
                using var entered = TestCallerAmbient.Instance.Enter(delivering);
                await delivery.Nudged(upTo).ConfigureAwait(false);
            }));
        }
    }

    private Delivery CreateDelivery(NeuronId id)
    {
        var journal = _os.Journal(id.Brain);
        var isDeclarative = _os.DeclarativeReacts.IsDeclarativeSubscriber(id);
        var delivery = new Delivery(
            id,
            journal,
            journal.MemoryJournal,
            new TestConsumer(_os, id),
            alias => _os.TypeOf(alias),
            _os.Clock,
            _counters,
            observed => RecordDelivered(id, observed),
            acceptBrainWide: isDeclarative ? (publisher, alias) => _os.DeclarativeReacts.Accepts(id, publisher, alias, _os.ClassOf, _os.TypeOf) : null);
        var init = delivery.Initialize();
        if (!init.IsCompletedSuccessfully)
        {
            if (init.IsFaulted && init.Exception?.InnerException is { } err) { ExceptionDispatchInfo.Capture(err).Throw(); }
            throw new InvalidOperationException("Expected synchronous delivery initialization.");
        }
        if (isDeclarative) { delivery.SeedDeclarative(_os.DeclarativeReacts.AliasesOf(id), _os.Clock.GetUtcNow()); }
        return delivery;
    }

    private void RecordDelivered(NeuronId id, SignalDelivery observed)
    {
        _os.NoteDelivery(observed);
        if (_os.ActivityTap is not { IsEnabled: true } tap) { return; }
        tap.Record(new BrainActivityEvent(
            BrainActivityKind.SignalDelivered,
            id.Brain,
            NeuronId.TryParse(observed.From, out var src) ? src : null,
            id,
            observed.Signal,
            Method: null,
            TestCause.Stamp().TraceId,
            DurationUs: 0,
            IsError: false,
            _os.Clock.GetUtcNow()));
    }

    private static void ValidateEnsure(TestNeuronHost subscriber, NeuronId from, Type[] signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        if (subscriber.Class.IsDefined(typeof(StatelessNeuronAttribute), false)) { throw new InvalidOperationException($"{subscriber.Class.FullName} is a [StatelessNeuron] and holds no synapses."); }
        if (from == subscriber.Id) { throw new ArgumentException("A neuron does not subscribe to itself.", nameof(from)); }
        if (signals.Length == 0) { throw new ArgumentException("A synapse names at least one signal type.", nameof(signals)); }
        foreach (var signal in signals)
        {
            if (signal is null || !typeof(Signal).IsAssignableFrom(signal)) { throw new ArgumentException($"{signal} is not a signal type.", nameof(signals)); }
        }
        if (from.Brain != subscriber.Id.Brain) { throw new UnauthorizedAccessException($"Neuron {subscriber.Id} may not subscribe to {from} of another brain."); }
    }
}
