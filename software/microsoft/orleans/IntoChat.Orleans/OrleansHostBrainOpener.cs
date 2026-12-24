using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Kernel.Platform;

namespace IntoChat.Orleans;

internal sealed class OrleansHostBrainOpener(OrleansBrainFactory factory) : IHostBrainOpener
{
    public ValueTask<IBrain> OpenBrainAsync(BrainId brainId, CancellationToken cancellationToken = default)
        => factory.OpenBrainAsync(brainId, options: null, cancellationToken);
}
