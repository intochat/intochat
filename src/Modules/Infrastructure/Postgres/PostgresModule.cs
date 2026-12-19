using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Modules.Postgres.Tables;
using IntoChat.OS.Modules.Postgres.Tables.Signals;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IntoChat.OS.Modules.Postgres;

[Module("postgres")]
public sealed class PostgresModule : DigitalBrain.Modules.Module, Host.Modules.IOsModule
{
    public const string ConnectionName = "postgres";
    public const string ProviderName = "Npgsql";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [Need.State("postgres")],
        Settings: [Setting.Of<PostgresModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ConnectionName))],
        Secrets: []);

    public static bool RequiresContainer => true;
    bool Host.Modules.IOsModule.RequiresContainer => RequiresContainer;

    public static System.Reflection.Assembly? Contracts => typeof(IPostgresServer).Assembly;
    System.Reflection.Assembly? Host.Modules.IOsModule.Contracts => Contracts;
    void Host.Modules.IOsModule.ConfigureServices(IServiceCollection services, IConfiguration configuration) => ConfigureServices(services, configuration);

    public static IntegrationSchema Integration => IntegrationSchema.For("postgres", "Postgres").RequiresSecret("ConnectionString").OffersSecret("AdminConnection");
    public static ConnectorDefinition Connector => new("postgres", "Postgres", ["connection-string"], ["postgres"]) { Neurons = [typeof(IPostgresServer), typeof(ITable)], Signals = [typeof(TableDefined), typeof(RowUpserted), typeof(RowDeleted)] };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddPostgres();
    }
}

internal static class PostgresHosting
{
    public const string DataSourceKey = "IntoChat.OS.Modules.Postgres";

    public static IServiceCollection AddPostgres(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(static d => d.ServiceType == typeof(PostgresRegistration))) { return services; }
        services.AddSingleton<PostgresRegistration>();
        services.AddOptions<PostgresModuleOptions>()
            .Validate(static o => !string.IsNullOrWhiteSpace(o.ConnectionName), "Postgres requires a connection name.")
            .ValidateOnStart();
        services.TryAddSingleton<PostgresSourceRegistry>();
        services.TryAddSingleton<IPostgresProvider, IntegrationPostgresProvider>();
        services.TryAddSingleton<ConnectionPostgresProviderFactory>();
        services.AddHealthChecks().AddCheck<PostgresHealthCheck>("postgres", tags: ["ready"]);
        services.TryAddSingleton<ITableStore, TableStore>();
        services.TryAddSingleton(static p => new GuestTables(() => p.GetService<DigitalBrain.Brains.IBrainResidencyRegistry>(), p.GetService<TimeProvider>()));
        services.TryAddSingleton(static p => new BrainDatabases(p.GetRequiredService<IModuleIntegrations<PostgresModule>>().Get("postgres")));
        services.TryAddSingleton<AppTablesSlot>();
        services.TryAddSingleton<ITablePlacements, TablePlacements>();
        services.TryAddSingleton<ConnectionTableStores>();
        services.AddSingleton<IIncomingGrainCallFilter, TableLifecycleGuard>();
        return services;
    }

    private sealed class PostgresRegistration;

    internal sealed class PostgresHealthCheck(IPostgresProvider provider, IModuleIntegrations<PostgresModule>? integrations = null) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            if (integrations is not null)
            {
                var snapshot = await integrations.Get("postgres").ReadAsync(cancellationToken).ConfigureAwait(false);
                if (snapshot.Status == IntegrationStatus.Unconfigured) { return HealthCheckResult.Healthy("Postgres integration is not configured."); }
                if (snapshot.Status != IntegrationStatus.Ready) { return HealthCheckResult.Degraded("Postgres integration is partially configured."); }
            }
            try
            {
                var connection = await provider.PingAsync(cancellationToken).ConfigureAwait(false);
                return connection.Connected
                    ? HealthCheckResult.Healthy("Postgres is reachable.")
                    : HealthCheckResult.Degraded("Postgres is unreachable.");
            }
            catch (PostgresUnavailableException) { return HealthCheckResult.Degraded("Postgres is unreachable."); }
        }
    }
}
