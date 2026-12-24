using IntoChat.Host.Persistence;
using IntoChat.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace IntoChat.Postgres;

public sealed class PostgresOrleansStorageProvider : IOrleansStorageProvider
{
    public string Name => "postgres";
    public int Priority => 100;

    public bool CanConfigure(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return !string.IsNullOrWhiteSpace(ResolveConnectionString(configuration));
    }

    public void Configure(ISiloBuilder silo, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = ResolveConnectionString(configuration)
            ?? throw new InvalidOperationException("No PostgreSQL connection string is configured.");

        var dataSource = NpgsqlDataSource.Create(connectionString);
        _ = silo.Services.AddSingleton(dataSource);
        _ = silo.UseIntoChatOrleansPostgres(connectionString, singleSiloLocal: false, sharedDataSource: dataSource);
    }

    private static string? ResolveConnectionString(IConfiguration configuration)
        => configuration.GetConnectionString("intochat-postgres")
            ?? configuration.GetConnectionString("postgres")
            ?? configuration["IntoChatOS:Storage:PostgresConnectionString"];
}
