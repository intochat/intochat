using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Runtime.Orleans.Persistence;
using IntoChat.Access;
using IntoChat.Host.Configuration;
using IntoChat.Modules.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Orleans.Providers;
using Orleans.Storage;

namespace IntoChat.Host.Persistence;

public static class HostOrleansPostgresExtensions
{
    public const string NpgsqlInvariant = "Npgsql";
    public const string BrainStateStorageName = "BrainState";

    private static readonly string[] SharedStorageNames =
    [
        BrainStateStorageName,
        IntoChatOSNames.PlatformGrainStorage,
        IntoChatOSNames.ClusterGrainStorage,
        IntoChatOSNames.GrainState,
    ];

    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(NpgsqlFactory))]
    public static void RegisterNpgsqlDbProviderFactory()
        => DbProviderFactories.RegisterFactory(NpgsqlInvariant, NpgsqlFactory.Instance);

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "NpgsqlFactory is statically preserved via DynamicDependency and registered in DbProviderFactories before Orleans AdoNet resolves it.")]
    [UnconditionalSuppressMessage(
        "AOT",
        "IL3050:RequiresDynamicCode",
        Justification = "Orleans AdoNet uses DbProviderFactories with the statically registered NpgsqlFactory.")]
    public static ISiloBuilder UseIntoChatOrleansPostgres(
        this ISiloBuilder silo,
        string connectionString,
        bool singleSiloLocal = false,
        NpgsqlDataSource? sharedDataSource = null)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        RegisterNpgsqlDbProviderFactory();
        ConfigureClusteringAndStorage(silo, connectionString, singleSiloLocal);
        ConfigureSharedDataSource(silo, connectionString, singleSiloLocal, sharedDataSource);
        return silo;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026:RequiresUnreferencedCode", Justification = "NpgsqlFactory is statically preserved.")]
    [UnconditionalSuppressMessage("AOT", "IL3050:RequiresDynamicCode", Justification = "Orleans AdoNet uses statically registered NpgsqlFactory.")]
    private static void ConfigureClusteringAndStorage(ISiloBuilder silo, string connectionString, bool singleSiloLocal)
    {
        _ = singleSiloLocal
            ? silo.UseLocalhostClustering()
            : silo.UseAdoNetClustering(options =>
            {
                options.Invariant = NpgsqlInvariant;
                options.ConnectionString = connectionString;
            });

        _ = silo.AddAdoNetGrainStorageAsDefault(options =>
        {
            options.Invariant = NpgsqlInvariant;
            options.ConnectionString = connectionString;
        });

        _ = silo.UseAdoNetReminderService(options =>
        {
            options.Invariant = NpgsqlInvariant;
            options.ConnectionString = connectionString;
        });
    }

    private static void ConfigureSharedDataSource(ISiloBuilder silo, string connectionString, bool singleSiloLocal, NpgsqlDataSource? sharedDataSource)
    {
        var dataSource = sharedDataSource ?? NpgsqlDataSource.Create(connectionString);
        _ = silo.ConfigureServices(services =>
        {
            services.TryAddSingleton(dataSource);
            services.TryAddSingleton<PostgresCommandGate>();
            services.TryAddSingleton(new PostgresBrainStateStore(dataSource));
            _ = services.Replace(ServiceDescriptor.Singleton<IResourceGrantStore>(new PostgresResourceGrantStore(dataSource)));
            _ = services.Replace(ServiceDescriptor.Singleton<IBrainPersistenceStore>(new PostgresBrainPersistenceStore(dataSource)));
            _ = services.Replace(ServiceDescriptor.Singleton<IntoChat.Chat.IConversationStore>(new PostgresConversationStore(dataSource)));
            _ = services.Replace(ServiceDescriptor.Singleton<IntoChat.Jobs.IJobStore>(new PostgresJobStore(dataSource)));
            foreach (var name in SharedStorageNames)
            {
                _ = services.AddKeyedSingleton<IGrainStorage>(
                    name,
                    static (sp, _) => sp.GetRequiredKeyedService<IGrainStorage>(ProviderConstants.DEFAULT_STORAGE_PROVIDER_NAME));
            }

            if (singleSiloLocal)
            {
                services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, EmbeddedPostgresMaintenanceService>());
            }
        });
    }
}

internal sealed class EmbeddedPostgresMaintenanceService(NpgsqlDataSource dataSource, PostgresCommandGate gate) : BackgroundService
{
    private static readonly TimeSpan MaintenanceInterval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(MaintenanceInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            await RunMaintenanceTickAsync(stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task RunMaintenanceTickAsync(CancellationToken ct)
    {
        try
        {
            await gate.ExecuteAsync(async token =>
            {
                await using var cmd = dataSource.CreateCommand("CHECKPOINT; VACUUM;");
                _ = await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceWarning("Embedded Postgres maintenance tick skipped: {0}", ex.Message);
        }
    }
}
