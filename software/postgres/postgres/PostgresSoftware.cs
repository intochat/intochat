using IntoChat.Capabilities;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Postgres.Software.Postgres.Contracts;
using Postgres.Software.Postgres.Internal;

namespace Postgres.Software.Postgres;

internal sealed class PostgresModuleOptionsValidator : IValidateOptions<PostgresModuleOptions>
{
    public ValidateOptionsResult Validate(string? name, PostgresModuleOptions options)
        => ValidateOptionsResult.Success;
}

[SoftwarePackage("postgres", ManifestName, "1.0.0")]
public sealed class PostgresSoftware : ISoftware<PostgresModuleOptions, PostgresModuleOptionsValidator>
{
    public const string ManifestName = "postgres";

    public static readonly SoftwareId PackageId = new("postgres", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "PostgreSQL",
        Description = "PostgreSQL provider for Orleans storage, ISqlDatabase, and ISqlTable.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(PostgresSoftware),
        NeuronTypes = [typeof(PostgresDatabase), typeof(PostgresTable)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(ISqlDatabase).Assembly,
        Provides = [new CapabilityId("sql", 1)],
        ProvidedCapabilities = ["data.sql", "data.sql.table", "orleans.storage.postgres"],
    };

    public static void BindOptions(PostgresModuleOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton<LocalPostgresHost>();
        services.AddHostedService(sp => sp.GetRequiredService<LocalPostgresHost>());
        services.AddSingleton<IOrleansStorageProvider>(new PostgresOrleansStorageProvider());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDataSourceContributor, PostgresDataSourceContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, PostgresSettingsContributor>());
    }
}
