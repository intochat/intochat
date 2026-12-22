using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Runtime.Orleans.Persistence;
using IntoChat.OS.Host.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace IntoChat.OS.Host.Persistence;

public static class HostOrleansPostgresExtensions
{
    public const string NpgsqlInvariant = "Npgsql";
    public const string BrainStateStorageName = "BrainState";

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
        bool singleSiloLocal = false)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        RegisterNpgsqlDbProviderFactory();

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

        _ = silo.AddAdoNetGrainStorage(BrainStateStorageName, options =>
        {
            options.Invariant = NpgsqlInvariant;
            options.ConnectionString = connectionString;
        });

        _ = silo.AddAdoNetGrainStorage(IntoChatOSNames.PlatformGrainStorage, options =>
        {
            options.Invariant = NpgsqlInvariant;
            options.ConnectionString = connectionString;
        });

        _ = silo.AddAdoNetGrainStorage(IntoChatOSNames.ClusterGrainStorage, options =>
        {
            options.Invariant = NpgsqlInvariant;
            options.ConnectionString = connectionString;
        });

        _ = silo.AddAdoNetGrainStorage(IntoChatOSNames.GrainState, options =>
        {
            options.Invariant = NpgsqlInvariant;
            options.ConnectionString = connectionString;
        });

        _ = silo.UseAdoNetReminderService(options =>
        {
            options.Invariant = NpgsqlInvariant;
            options.ConnectionString = connectionString;
        });

        var dataSource = NpgsqlDataSource.Create(connectionString);
        _ = silo.ConfigureServices(services =>
        {
            services.TryAddSingleton(dataSource);
            services.Replace(ServiceDescriptor.Singleton<IBrainPersistenceStore>(
                new PostgresBrainPersistenceStore(dataSource)));
        });

        return silo;
    }
}
