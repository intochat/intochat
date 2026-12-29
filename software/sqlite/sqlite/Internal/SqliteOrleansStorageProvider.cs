using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Hosting;
using Orleans.Providers;
using Orleans.Runtime;
using Orleans.Storage;

namespace Sqlite.Software.Sqlite.Internal;

internal sealed class SqliteOrleansStorageProvider : IOrleansStorageProvider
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

    public string Name => "sqlite";
    public int Priority => 50;

    public bool CanConfigure(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.Equals(configuration["IntoChatOS:Storage:UseInMemory"], "true", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(configuration["IntoChatOS:Software:sqlite:sqlite:Enabled"], "false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (OperatingSystem.IsIOS() || OperatingSystem.IsAndroid())
        {
            return true;
        }

        var explicitProvider = configuration["IntoChatOS:Storage:Provider"];
        if (string.Equals(explicitProvider, "sqlite", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(explicitProvider))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(configuration["IntoChatOS:Software:sqlite:sqlite:DatabasePath"]))
        {
            return true;
        }

        var topology = configuration["IntoChatOS:Topology"];
        return string.IsNullOrWhiteSpace(topology)
            || string.Equals(topology, "local", StringComparison.OrdinalIgnoreCase)
            || string.Equals(topology, "sovereign", StringComparison.OrdinalIgnoreCase);
    }

    public void Configure(ISiloBuilder silo, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(configuration);

        var dbPath = ResolveDatabasePath(configuration);
        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var connectionString = $"Data Source={dbPath};Mode=ReadWriteCreate;Pooling=True";
        silo.UseLocalhostClustering();

        foreach (var storeName in StoreNames)
        {
            silo.Services.AddKeyedSingleton<IGrainStorage>(storeName, (sp, _) =>
                new SqliteGrainStorage(
                    storeName,
                    connectionString,
                    sp.GetRequiredService<IGrainStorageSerializer>(),
                    sp.GetService<TimeProvider>() ?? TimeProvider.System));
        }

        silo.Services.AddSingleton<IGrainStorage>(sp =>
            sp.GetRequiredKeyedService<IGrainStorage>(ProviderConstants.DEFAULT_STORAGE_PROVIDER_NAME));
        silo.Services.AddSingleton<IReminderTable>(_ => new SqliteReminderTable(connectionString));
        silo.AddReminders();
    }

    public static string ResolveDatabasePath(IConfiguration configuration)
    {
        var explicitPath = configuration["IntoChatOS:Software:sqlite:sqlite:DatabasePath"];
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return Path.GetFullPath(explicitPath.Trim());
        }

        var home = configuration["IntoChatOS:Home"];
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Environment.GetEnvironmentVariable("INTOCHAT_HOME");
        }

        if (string.IsNullOrWhiteSpace(home))
        {
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        }

        return Path.Combine(Path.GetFullPath(home.Trim()), "state", "orleans.db");
    }
}
