using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Host;
using IntoChat.Host.Machine;
using IntoChat.Host.Orleans;
using IntoChat.Modules.Devices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Infrastructure.HostEdge;

internal sealed partial class HostAccessRootProvider(
    IServiceProvider services,
    MachineId thisMachine,
    ILogger<HostAccessRootProvider> logger) : IConsentedFolderRootProvider
{
    private readonly ILogger _logger = logger;

    public async Task<string[]> GetConsentedRootsAsync(string brainId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(brainId))
        {
            return [];
        }

        try
        {
            var edge = services.GetService<CallerAuthority>();
            using var scope = edge?.Enter(edge.Module(HostEdgeHosting.ManifestName, new BrainId(brainId)));
            var key = $"{brainId}:{thisMachine.Value}";
            var access = SiloNeurons.Get<IHostAccess>(services, PlainNeuronContracts.IdOf(typeof(IHostAccess), key));
            return await access.Roots().ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnReadingConsentedRoots(_logger, error);
            return [];
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed reading consented host folder roots")]
    private static partial void WarnReadingConsentedRoots(ILogger logger, Exception exception);
}
