using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Contracts;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Microsoft.Windows;

internal sealed partial class WindowsConsentedFolderRootProvider(
    IServiceProvider services,
    MachineId thisMachine,
    ILogger<WindowsConsentedFolderRootProvider>? logger = null) : IConsentedFolderRootProvider
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<WindowsConsentedFolderRootProvider>.Instance;
    public async Task<string[]> GetConsentedRootsAsync(string brainId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(brainId))
        {
            return [];
        }

        try
        {
            var edge = services.GetService<EdgeAuthority>();
            using var scope = edge?.Enter(edge.Module(WindowsModule.ManifestName, new BrainId(brainId)));
            var connectionKey = ConnectionKeys.For(brainId, WindowsModule.ManifestName, thisMachine.Value);
            var windows = SiloNeurons.Get<IWindows>(services, PlainNeuronContracts.IdOf(typeof(IWindows), connectionKey));
            return await windows.Roots().ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_reading_consented_Windows_folder_roo(_logger, error);
            return [];
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading consented Windows folder roots")]
    private static partial void Warn_reading_consented_Windows_folder_roo(ILogger logger, Exception exception);
}
