using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Runtime.Orleans.Synapses;

internal sealed class JournalCursorLookup(
    IServiceProvider services,
    IOptions<RetentionOptions> options,
    TimeProvider time) : ISynapseCursorLookup
{
    public async ValueTask<long?> LowestLive(string brainKey, NeuronId publisher)
    {
        var coordinator = services.GetService<OrleansBrainCoordinator>();
        if (coordinator is null || coordinator.TryOpen(brainKey) is not { } journal)
        {
            return null;
        }

        await journal.EnsureLoadedAsync().ConfigureAwait(false);
        var cutoff = time.GetUtcNow() - options.Value.StaleCursorAfter;
        var lowest = journal.Subscriptions.LowestLive(publisher, cutoff);
        return lowest is null ? null : journal.SequenceAt(publisher, lowest.Value);
    }
}
