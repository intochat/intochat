using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Sqlite;

[DigitalBrain.Modules.Module("sqlite")]
public sealed class SqliteModule : DigitalBrain.Modules.Module, IntoChat.OS.Host.Modules.IOsModule
{
    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [DigitalBrain.Modules.Need.State("sqlite")],
        Settings: [DigitalBrain.Modules.Setting.Of<SqliteModuleOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId("sqlite")))],
        Secrets: []);

    public static bool RequiresContainer => false;
    bool IntoChat.OS.Host.Modules.IOsModule.RequiresContainer => RequiresContainer;

    public static System.Reflection.Assembly? Contracts => typeof(ISqlite).Assembly;
    System.Reflection.Assembly? IntoChat.OS.Host.Modules.IOsModule.Contracts => Contracts;

    void IntoChat.OS.Host.Modules.IOsModule.ConfigureServices(IServiceCollection services, IConfiguration configuration)
        => ConfigureServices(services, configuration);

    public static ConnectorDefinition Connector => new("sqlite", "SQLite", ["path"], ["sqlite"])
    {
        Neurons = [typeof(ISqlite)]
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<SqliteModuleOptions>()
            .Bind(configuration.GetSection(ModuleConfiguration.ModuleOptionsSection(new ModuleId("sqlite"))));
        services.TryAddSingleton<ISqliteProvider, SqliteProvider>();
    }
}
