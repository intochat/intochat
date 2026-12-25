using IntoChat.Sdk.Orleans;
using IntoChat.Sqlite.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Sqlite;

[SoftwarePackage("sqlite", "sqlite", "3.49.0")]
public sealed class SqliteSoftware : ISoftware
{
    public static readonly SoftwareId PackageId = new("sqlite", "sqlite");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "3.49.0")
    {
        Title = "SQLite Local State Provider",
        Description = "Zero-daemon embedded WAL state and relational storage provider for instant local desktop and appliance boot.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(SqliteSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(SqliteStorageStatus).Assembly,
        ProvidedCapabilities = ["storage.state", "storage.sql"],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IOrleansStorageProvider>(new SqliteOrleansStorageProvider()));
    }
}
