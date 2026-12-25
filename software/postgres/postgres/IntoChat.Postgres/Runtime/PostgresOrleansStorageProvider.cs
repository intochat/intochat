using IntoChat.Host.Configuration;
using IntoChat.Host.Persistence;
using IntoChat.Orleans;
using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace IntoChat.Postgres;

public sealed class PostgresOrleansStorageProvider : IOrleansStorageProvider
{
    public string Name => "postgres";
    public int Priority => 100;

    public bool CanConfigure(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.Equals(configuration["IntoChatOS:Software:postgres:postgres:Enabled"], "false", StringComparison.OrdinalIgnoreCase)
            || string.Equals(configuration["IntoChatOS:Storage:Provider"], "sqlite", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !string.IsNullOrWhiteSpace(ResolveConnectionString(configuration));
    }

    public void Configure(ISiloBuilder silo, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = ResolveConnectionString(configuration)
            ?? throw new InvalidOperationException("No PostgreSQL connection string is configured.");

        var existingDataSource = silo.Services
            .FirstOrDefault(static d => d.ServiceType == typeof(NpgsqlDataSource) && d.ImplementationInstance is NpgsqlDataSource)
            ?.ImplementationInstance as NpgsqlDataSource;

        var dataSource = existingDataSource ?? NpgsqlDataSource.Create(connectionString);
        silo.Services.TryAddSingleton(dataSource);

        var topology = configuration[IntoChatOSNames.TopologyKey];
        var singleSiloLocal = IntoChatOSNames.IsSovereignTopology(topology)
            || string.Equals(topology, IntoChatOSNames.TopologyLocal, StringComparison.OrdinalIgnoreCase);

        _ = silo.UseIntoChatOrleansPostgres(connectionString, singleSiloLocal: singleSiloLocal, sharedDataSource: dataSource);
    }

    private static string? ResolveConnectionString(IConfiguration configuration)
        => configuration.GetConnectionString("intochat-postgres")
            ?? configuration.GetConnectionString("postgres")
            ?? configuration["IntoChatOS:Storage:PostgresConnectionString"];
}
