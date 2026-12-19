using Microsoft.Extensions.Hosting;

namespace IntoChat.OS.Modules.AI.Models;

public sealed class ModelsDevSyncService : BackgroundService
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(24);
    private readonly ModelsDevRegistry _registry;

    public ModelsDevSyncService(ModelsDevRegistry registry)
    {
        _registry = registry;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _registry.RefreshAsync(force: false, stoppingToken).ConfigureAwait(false);

        using var timer = new PeriodicTimer(RefreshInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            await _registry.RefreshAsync(force: true, stoppingToken).ConfigureAwait(false);
        }
    }
}
