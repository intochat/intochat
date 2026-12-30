using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Orleans;
using Orleans.Hosting;
using Orleans.Providers;
using Orleans.Runtime;
using Orleans.Storage;

namespace Postgres.Software.Postgres.Internal;

internal sealed class PostgresOrleansStorageProvider : IOrleansStorageProvider
{
    private static readonly string[] StoreNames =
    [
        ProviderConstants.DEFAULT_STORAGE_PROVIDER_NAME,
        "brain",
        "brain-state",
        "BrainState",
        "cluster",
        "platform",
        "grainstate",
        "PubSubStore",
    ];

    public string Name => "postgres";

    public int Priority => 100;

    public bool CanConfigure(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.Equals(configuration["IntoChatOS:Storage:UseInMemory"], "true", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var cs = ResolveConnectionString(configuration);
        return !string.IsNullOrWhiteSpace(cs);
    }

    public void Configure(ISiloBuilder silo, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(configuration);

        var cs = ResolveConnectionString(configuration)
            ?? throw new InvalidOperationException("PostgreSQL connection string is not configured.");

        silo.Services.TryAddSingleton(_ => NpgsqlDataSource.Create(cs));
        silo.UseDynamicLocalhostClustering(configuration);

        foreach (var storeName in StoreNames)
        {
            silo.Services.AddKeyedSingleton<IGrainStorage>(storeName, (sp, _) =>
                new PostgresGrainStorage(
                    storeName,
                    sp.GetRequiredService<NpgsqlDataSource>(),
                    sp.GetRequiredService<IGrainStorageSerializer>(),
                    sp.GetService<TimeProvider>() ?? TimeProvider.System));
        }

        silo.Services.AddSingleton<IGrainStorage>(sp =>
            sp.GetRequiredKeyedService<IGrainStorage>(ProviderConstants.DEFAULT_STORAGE_PROVIDER_NAME));
        silo.Services.AddSingleton<IReminderTable>(sp =>
            new PostgresReminderTable(sp.GetRequiredService<NpgsqlDataSource>()));
        silo.AddReminders();
    }

    internal static string? ResolveConnectionString(IConfiguration configuration)
        => configuration["IntoChatOS:Software:postgres:postgres:ConnectionString"]
            ?? configuration.GetConnectionString("intochat-db")
            ?? configuration.GetConnectionString("postgres");
}
