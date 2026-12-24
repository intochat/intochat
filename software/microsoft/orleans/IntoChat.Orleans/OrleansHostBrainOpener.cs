using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Host.Runtime;
using IntoChat.Kernel.Platform;

namespace IntoChat.Orleans;

internal sealed class OrleansHostBrainOpener(
    OrleansBrainFactory factory,
    DefaultBrainTopologyInitializer? initializer = null) : IHostBrainOpener
{
    public ValueTask<IBrain> OpenBrainAsync(BrainId brainId, CancellationToken cancellationToken = default)
        => initializer is not null
            ? initializer.OpenAndWireOrleansBrainAsync(factory, brainId, cancellationToken)
            : factory.OpenBrainAsync(brainId, options: null, cancellationToken);
}
