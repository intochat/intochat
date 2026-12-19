using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Units;

namespace DigitalBrain.Testing;

internal sealed partial class SynapseRegistry
{
    public IReadOnlyList<Wire> Of(NeuronId subscriber)
    {
        var view = _os.Journal(subscriber.Brain).MemoryJournal;
        var subs = view.Subscriptions.All.FirstOrDefault(s => s.Subscriber == subscriber);
        if (subs is null) { return []; }
        var list = new List<Wire>();
        foreach (var entry in subs.Entries)
        {
            var from = entry.Source ?? BrainWideOf(subscriber.Brain);
            foreach (var alias in entry.Aliases)
            {
                if (_os.TypeOf(alias) is { } type) { list.Add(new Wire(from, type, subscriber)); }
            }
        }
        return [.. list.OrderBy(s => s.From.ToString(), StringComparer.Ordinal).ThenBy(s => s.Signal.FullName, StringComparer.Ordinal)];
    }

    public ObservedWire[] All()
    {
        var list = new List<ObservedWire>();
        foreach (var b in _os.AllBrains)
        {
            var view = _os.Journal(b).MemoryJournal;
            foreach (var subs in view.Subscriptions.All)
            {
                foreach (var entry in subs.Entries)
                {
                    var from = entry.Source?.ToString() ?? BrainWide;
                    foreach (var alias in entry.Aliases) { list.Add(new ObservedWire(from, subs.Subscriber.ToString(), alias)); }
                }
            }
        }
        return [.. list];
    }

    public long? Cursor(NeuronId subscriber, NeuronId source)
    {
        var view = _os.Journal(subscriber.Brain).MemoryJournal;
        var subs = view.Subscriptions.All.FirstOrDefault(s => s.Subscriber == subscriber);
        if (subs is null) { return null; }
        var isWide = source.Key == BrainWide;
        var entry = subs.Entries.FirstOrDefault(e => isWide ? e.Source is null : e.Source == source);
        if (entry is null) { return null; }
        return isWide ? entry.Cursor.Value : view.SequenceAt(source, entry.Cursor);
    }

    public long? LowestLiveCursor(NeuronId publisher)
    {
        var view = _os.Journal(publisher.Brain).MemoryJournal;
        var cutoff = _os.Clock.GetUtcNow() - _os.Options.StaleCursorAfter;
        return view.Subscriptions.LowestLive(publisher, cutoff)?.Value;
    }

    public IReadOnlyList<NeuronId> Behind()
    {
        var seen = new HashSet<NeuronId>();
        var list = new List<NeuronId>();
        foreach (var b in _os.AllBrains)
        {
            var view = _os.Journal(b).MemoryJournal;
            foreach (var sub in view.Subscriptions.Due(view, alias => _os.TypeOf(alias), slack: 0))
            {
                if (seen.Add(sub)) { list.Add(sub); }
            }
            foreach (var sub in _os.DeclarativeReacts.Due(b, view, _os.ClassOf, _os.TypeOf))
            {
                if (seen.Add(sub)) { list.Add(sub); }
            }
        }
        return list;
    }

    private sealed class TestAdmission(TestOS os) : IAdmission
    {
        public async Task Admit(NeuronId subscriber, NeuronId publisher, string[] signalAliases, CancellationToken ct = default)
        {
            var signals = signalAliases.Select(os.TypeOf).Where(t => t is not null).Cast<Type>().ToArray();
            var source = await os.HostAsync(publisher).ConfigureAwait(false);
            var request = new SynapseRequest(subscriber, signals);
            await os.Track(source.Turn(interleave: false, async neuron =>
            {
                await NeuronAttachment.Admit(neuron, request).ConfigureAwait(false);
                return 0;
            })).ConfigureAwait(false);
        }
    }

    private sealed class TestConsumer(TestOS os, NeuronId subscriber) : ISignalConsumer
    {
        public bool TakesUntyped => os.ClassOf(subscriber.Type) is { } type && typeof(ISynapseReceiver).IsAssignableFrom(type);

        public async Task Consume(JournaledSignal signal, Func<IDisposable> openScope, CancellationToken ct)
        {
            var host = await os.HostAsync(subscriber).ConfigureAwait(false);
            await os.Track(host.Turn(interleave: false, async neuron =>
            {
                using var reacting = TestCallerAmbient.Instance.Enter(DeliveryCaller.Of(TestCallerAmbient.Instance.Current, subscriber.Brain));
                using var scope = openScope();
                TestCause.Enter(signal.Publisher, signal.Sequence, signal.TraceId);
                await Reactions.Dispatch(neuron, signal, ct).ConfigureAwait(false);
                return 0;
            })).ConfigureAwait(false);
        }
    }
}
