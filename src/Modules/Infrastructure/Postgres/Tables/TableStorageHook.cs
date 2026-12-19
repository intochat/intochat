using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Postgres.Tables;

internal sealed class TableStorageHook(IServiceProvider services) : IAppStorageHook
{
    private bool IsPostgresActive
        => services.GetService<IReadOnlyList<ModuleStatus>>() is not { } statuses
            || statuses.Any(status => status.Module.Value == "postgres" && status.State == ModuleState.Active);

    private ITableIndex Index(string brainId, string appKey)
        => SiloNeurons.Get<ITableIndex>(services, new TableOwner(brainId, appKey).Key);

    public async Task OnRetired(string brainId, string appKey, CancellationToken cancellationToken)
    {
        if (!IsPostgresActive) { return; }
        await Index(brainId, appKey).Retire();
    }

    public async Task OnCreated(string brainId, string appKey, CancellationToken cancellationToken)
    {
        if (!IsPostgresActive) { return; }
        await Index(brainId, appKey).Reopen();
    }

    public async Task RequireRebindable(string brainId, string appKey, string slot, CancellationToken cancellationToken)
    {
        if (!IsPostgresActive || slot != AppTablesSlot.Name) { return; }
        if ((await Index(brainId, appKey).ReadTables()).Length > 0)
        {
            throw new InvalidOperationException("The tables slot cannot be rebound while this app owns tables.");
        }
    }
}
