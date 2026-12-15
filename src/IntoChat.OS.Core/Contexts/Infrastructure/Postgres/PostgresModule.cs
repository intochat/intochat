using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using IntoChat.OS.Modules.Postgres.Tables;
using IntoChat.OS.Modules.Postgres.Tables.Signals;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Postgres;

[DigitalBrain.Modules.Module("postgres")]
public sealed class PostgresModule : DigitalBrain.Modules.Module, IntoChat.OS.Host.Modules.IOsModule
{
    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [DigitalBrain.Modules.Need.State("postgres")],
        Settings: [DigitalBrain.Modules.Setting.Of<PostgresModuleOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId("postgres")))],
        Secrets: []);

    public static bool RequiresContainer => true;
    bool IntoChat.OS.Host.Modules.IOsModule.RequiresContainer => RequiresContainer;

    public static System.Reflection.Assembly? Contracts => typeof(IPostgresServer).Assembly;
    System.Reflection.Assembly? IntoChat.OS.Host.Modules.IOsModule.Contracts => Contracts;
    void IntoChat.OS.Host.Modules.IOsModule.ConfigureServices(IServiceCollection services, IConfiguration configuration) => ConfigureServices(services, configuration);

    public static IntegrationSchema Integration => IntegrationSchema.For("postgres", "Postgres").RequiresSecret("ConnectionString").OffersSecret("AdminConnection");
    public static ConnectorDefinition Connector => new("postgres", "Postgres", ["connection-string"], ["postgres"]) { Neurons = [typeof(IPostgresServer), typeof(ITable)], Signals = [typeof(TableDefined), typeof(RowUpserted), typeof(RowDeleted)] };

    public const string ConnectionName = "postgres";
    public const string ProviderName = "Npgsql";

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddPostgres();
    }
}
