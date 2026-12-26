using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Configuration;
using Orleans.Hosting;

namespace Postgres.Software.Postgres.Internal;

internal sealed class PostgresOrleansStorageProvider : IOrleansStorageProvider
{
    public string Name => "postgres";

    public int Priority => 100;

    public bool CanConfigure(IConfiguration configuration)
    {
        var cs = ResolveConnectionString(configuration);
        return !string.IsNullOrWhiteSpace(cs);
    }

    public void Configure(ISiloBuilder silo, IConfiguration configuration)
    {
        var cs = ResolveConnectionString(configuration)
            ?? throw new InvalidOperationException("PostgreSQL connection string is not configured.");

        silo.UseAdoNetClustering(options =>
        {
            options.Invariant = "Npgsql";
            options.ConnectionString = cs;
        });

        silo.AddAdoNetGrainStorage(BrainStorage.Store, options =>
        {
            options.Invariant = "Npgsql";
            options.ConnectionString = cs;
        });

        silo.UseAdoNetReminderService(options =>
        {
            options.Invariant = "Npgsql";
            options.ConnectionString = cs;
        });
    }

    private static string? ResolveConnectionString(IConfiguration configuration)
        => configuration["IntoChatOS:Software:postgres:postgres:ConnectionString"]
            ?? configuration.GetConnectionString("postgres");
}
