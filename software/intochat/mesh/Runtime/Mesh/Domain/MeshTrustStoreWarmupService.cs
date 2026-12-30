using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Domain;

internal sealed partial class MeshTrustStoreWarmupService(
    DynamicMeshTrustStore trustStore,
    ILogger<MeshTrustStoreWarmupService>? logger = null) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await trustStore.EnsureHydratedAsync(brainId: null, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null)
            {
                LogWarmupSkipped(logger, ex);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping Mesh trust store startup warmup.")]
    private static partial void LogWarmupSkipped(ILogger logger, Exception exception);
}
