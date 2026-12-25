using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Kernel.Platform;
using IntoChat.Neurons;

namespace IntoChat.Orleans;

internal sealed class OrleansHostBrainOpener(
    OrleansBrainFactory factory,
    IEnumerable<IBrainSignalResponder> responders) : IHostBrainOpener
{
    private readonly IBrainSignalResponder[] _responders = [.. responders];

    public async ValueTask<IBrain> OpenBrainAsync(BrainId brainId, CancellationToken cancellationToken = default)
    {
        var inner = await factory.OpenBrainAsync(brainId, cancellationToken).ConfigureAwait(false);
        return _responders.Length == 0 ? inner : new SignalRoutingBrain(inner, _responders);
    }
}
