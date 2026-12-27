using Sqlite.Software.Sqlite.Contracts;
using IntoChat.Capabilities;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Settings;
using Sqlite.Software.Sqlite.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Sqlite.Software.Sqlite;

internal sealed class SqliteOptionsValidator : IValidateOptions<SqliteOptions>
{
    public ValidateOptionsResult Validate(string? name, SqliteOptions options)
        => ValidateOptionsResult.Success;
}

[SoftwarePackage("sqlite", ManifestName, "1.0.0")]
public sealed class SqliteSoftware : ISoftware<SqliteOptions, SqliteOptionsValidator>
{
    public const string ManifestName = "sqlite";

    public static readonly SoftwareId PackageId = new("sqlite", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "SQLite Sovereign Storage",
        Description = "Zero-Docker sovereign SQLite WAL storage provider for Orleans grains, reminders, and read-only .sqlite inspection.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(SqliteSoftware),
        NeuronTypes = [typeof(SqliteDatabase)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(ISqlDatabase).Assembly,
        Provides = [new CapabilityId("sqlite", 1)],
        ProvidedCapabilities = ["data.sql.sqlite", "orleans.storage.sqlite"],
    };

    public static void BindOptions(SqliteOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton<IOrleansStorageProvider>(new SqliteOrleansStorageProvider());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDataSourceContributor, SqliteDataSourceContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, SqliteSettingsContributor>());
    }
}
