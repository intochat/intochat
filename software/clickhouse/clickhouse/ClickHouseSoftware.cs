using ClickHouse.Software.ClickHouse.Contracts;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Settings;
using ClickHouse.Software.ClickHouse.Internal;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ClickHouse.Software.ClickHouse;

[SoftwarePackage("clickhouse", "clickhouse", "1.0.0")]
public sealed class ClickHouseSoftware : ISoftware<ClickHouseOptions, ClickHouseOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("clickhouse", "clickhouse");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "ClickHouse",
        Description = "ClickHouse analytical SQL database provider implementing ISqlDatabase with SqlReadOnlyGuard.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(ClickHouseSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(ClickHouseOptions).Assembly,
        ProvidedCapabilities = ["data.sql.clickhouse@1"],
        AllowedEgressSniHosts = ["localhost", "127.0.0.1"],
        Secrets =
        [
            new SecretDeclaration(
                "connector.clickhouse.key",
                "ClickHouse HTTP Key",
                AllowedSniHosts: ["localhost", "127.0.0.1"]),
        ],
    };

    public static void BindOptions(ClickHouseOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDataSourceContributor, ClickHouseDataSourceContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, ClickHouseSettingsContributor>());
        services.AddSoftwareHttpClient<ClickHouseHttpClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.Header("X-ClickHouse-Key", "connector.clickhouse.key"),
            resilience: HttpResilienceProfile.Standard,
            configure: static c => c.BaseAddress = new Uri("http://localhost:8123/"));
    }
}
