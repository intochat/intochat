using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.ClickHouse;

[DigitalBrain.Modules.Module(ClickHouseModule.ManifestName)]
public sealed class ClickHouseModule : DigitalBrain.Modules.Module, IntoChat.OS.Host.Modules.IOsModule
{
    internal const string ManifestName = "clickhouse";

    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [DigitalBrain.Modules.Need.State("clickhouse")],
        Settings: [DigitalBrain.Modules.Setting.Of<ClickHouseModuleOptions>(DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(ClickHouseModule.ManifestName))],
        Secrets: [DigitalBrain.Modules.Secret.Named("connection-string")]);

    public static bool RequiresContainer => true;
    bool IntoChat.OS.Host.Modules.IOsModule.RequiresContainer => RequiresContainer;

    public static System.Reflection.Assembly? Contracts => typeof(Query.IClickHouse).Assembly;
    System.Reflection.Assembly? IntoChat.OS.Host.Modules.IOsModule.Contracts => Contracts;
    void IntoChat.OS.Host.Modules.IOsModule.ConfigureServices(IServiceCollection services, IConfiguration configuration) => ConfigureServices(services, configuration);

    public static IntegrationSchema Integration => IntegrationSchema.For("clickhouse", "ClickHouse").RequiresSecret("ConnectionString");
    public static ConnectorDefinition Connector => new("clickhouse", "ClickHouse", ["connection-string"], ["clickhouse"]) { Neurons = [typeof(Query.IClickHouse)], Signals = [] };

    public const string DriverProviderName = "ClickHouse";

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<ClickHouseModuleOptions>()
            .Validate(static options => string.Equals(options.Provider, DriverProviderName, StringComparison.OrdinalIgnoreCase),
                "ClickHouse requires the module option Provider=ClickHouse.");
        services.AddHttpClient(ClickHouseRegistration.HttpClientName, static client => client.Timeout = TimeSpan.FromMinutes(2));
        services.TryAddSingleton<IntegrationClickHouseProvider>();
        services.TryAddSingleton<IClickHouseProvider>(provider => provider.GetRequiredService<IntegrationClickHouseProvider>());
        services.AddSingleton<IIntegrationStartup>(provider => provider.GetRequiredService<IntegrationClickHouseProvider>());
        services.TryAddSingleton<IClickHouseSourceFactory, ClickHouseClientSourceFactory>();
        services.AddHealthChecks().AddCheck<ClickHouseHealthCheck>("clickhouse", tags: ["ready"]);
    }
}
