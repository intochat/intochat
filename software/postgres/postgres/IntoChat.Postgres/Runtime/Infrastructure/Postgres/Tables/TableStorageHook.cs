using IntoChat.Access;
using IntoChat.Host.Modules;
using IntoChat.Host.Orleans;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Postgres.Tables;

internal sealed class TableStorageHook(IServiceProvider services)
{
    private bool IsPostgresActive
        => services.GetService<IReadOnlyList<ModuleStatus>>() is not { } statuses
            || statuses.Any(status => status.Module.Value == "postgres" && status.State == ModuleState.Active);

    private ITableIndex Index(string brainId, string appKey)
        => SiloNeurons.Get<ITableIndex>(services, new TableOwner(brainId, appKey).Key);

    private IDisposable? EnterKernelAuthority(string brainId)
        => services.GetService<CallerAuthority>()?.EnterKernel(new BrainId(brainId));

    public async Task OnRetired(string brainId, string appKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsPostgresActive) { return; }
        using var _ = EnterKernelAuthority(brainId);
        await Index(brainId, appKey).Retire();
    }

    public async Task OnCreated(string brainId, string appKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsPostgresActive) { return; }
        using var _ = EnterKernelAuthority(brainId);
        await Index(brainId, appKey).Reopen();
    }

    public async Task RequireRebindable(string brainId, string appKey, string slot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsPostgresActive || slot != AppTablesSlot.Name) { return; }
        using var _ = EnterKernelAuthority(brainId);
        if ((await Index(brainId, appKey).ReadTables()).Length > 0)
        {
            throw new InvalidOperationException("The tables slot cannot be rebound while this app owns tables.");
        }
    }
}
