using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Modules.Postgres.Tables;
using IntoChat.Modules.Postgres.Tables.Signals;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IntoChat.Modules.Postgres;

public static class PostgresHosting
{
    public const string ConnectionName = "postgres";
    public const string ProviderName = "Npgsql";
    public const string DataSourceKey = "IntoChat.Modules.Postgres";

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For("postgres", "Postgres")
        .RequiresSecret("ConnectionString")
        .OffersSecret("AdminConnection");

    public static ConnectorDefinition Connector { get; } = new("postgres", "Postgres", ["connection-string"], ["postgres"])
    {
        Neurons = [typeof(IPostgresServer), typeof(ITable)],
        Signals = [typeof(TableDefined), typeof(RowUpserted), typeof(RowDeleted)],
    };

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
        services.TryAddSingleton(static p => new GuestTables(() => p.GetService<IntoChat.Brains.IBrainResidencyRegistry>(), p.GetService<TimeProvider>()));
        services.TryAddSingleton<BrainDatabases>();
        services.TryAddSingleton<AppTablesSlot>();
        services.TryAddSingleton<ITablePlacements, TablePlacements>();
        services.TryAddSingleton<ConnectionTableStores>();
        services.AddSingleton<IIncomingGrainCallFilter, TableLifecycleGuard>();
        return services;
    }

    private sealed class PostgresRegistration;

    internal sealed class PostgresHealthCheck(IPostgresProvider provider, IConfiguration? configuration = null) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            if (configuration is not null && string.IsNullOrWhiteSpace(configuration.IntegrationValue("postgres", "ConnectionString") ?? configuration.GetConnectionString("postgres")))
            {
                return HealthCheckResult.Healthy("Postgres integration is not configured.");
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
