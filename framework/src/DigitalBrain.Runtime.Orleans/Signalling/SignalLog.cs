using DigitalBrain.Kernel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans.Signalling;

public static class SignalLog
{
    public const string GapAlias = "synapse.gap";

    public static bool IsGap(SessionSignal signal) => signal.Alias == GapAlias;

    public static string Alias(Type signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return signal.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias
            ?? throw new ArgumentException($"{signal.Name} is not a [Signal] record.", nameof(signal));
    }

    public static async Task<SessionSignal?> Newest(IBrainJournalWriter journal, NeuronId publisher, string alias, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        var head = await journal.ReadSince(publisher.Brain.Value, publisher.ToString(), 0, 1, cancellationToken).ConfigureAwait(false);
        if (head.Last <= head.Floor) { return null; }
        var since = Math.Max(head.Floor, head.Last - SignalPage.MaxLimit);
        while (true)
        {
            var page = await journal.ReadSince(publisher.Brain.Value, publisher.ToString(), since, SignalPage.MaxLimit, cancellationToken).ConfigureAwait(false);
            if (page.Signals.LastOrDefault(entry => entry.Type == alias) is { } last) { return ToSignal(last); }
            if (since <= page.Floor) { return null; }
            since = Math.Max(page.Floor, since - SignalPage.MaxLimit);
        }
    }

    public static async IAsyncEnumerable<SessionSignal> Live(IServiceProvider services, NeuronId source, string[] aliases, string session, Func<Task> onSubscribed,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(aliases);
        ArgumentNullException.ThrowIfNull(onSubscribed);
        var channel = SiloNeurons.Get<ISessionSynapses>(services, SessionSynapses.For(source.Brain, session));
        try
        {
            await channel.Subscribe(source, aliases).WaitAsync(cancellationToken).ConfigureAwait(false);
            await onSubscribed().ConfigureAwait(false);
            long acked = 0;
            while (true)
            {
                SessionBatch? batch;
                try { batch = await channel.Next(acked, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false); }
                catch (TimeoutException) when (!cancellationToken.IsCancellationRequested) { continue; }
                if (batch is null) { continue; }
                foreach (var entry in batch.Signals) { yield return entry; }
                acked = batch.Number;
            }
        }
        finally
        {
            await channel.End().ConfigureAwait(false);
        }
    }

    public static SessionSignal ToSignal(JournalSignalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        using var document = JsonDocument.Parse(entry.Json);
        return new SessionSignal(entry.Publisher, entry.Sequence, entry.Type, document.RootElement.Clone(), entry.At);
    }
}
