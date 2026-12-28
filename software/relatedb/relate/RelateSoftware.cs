using RelateDb.Software.Relate.Contracts;
using IntoChat.Capabilities;
using IntoChat.Sdk.Identity.Access;
using RelateDb.Software.Relate.Internal;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace RelateDb.Software.Relate;

internal sealed class RelateOptionsValidator : IValidateOptions<RelateOptions>
{
    public ValidateOptionsResult Validate(string? name, RelateOptions options)
        => options.MaxRowsPerQuery is >= 1 and <= 10_000
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("MaxRowsPerQuery must be in [1, 10000].");
}

[SoftwarePackage("relatedb", ManifestName, "1.0.0")]
public sealed class RelateSoftware : ISoftware<RelateOptions, RelateOptionsValidator>
{
    public const string ManifestName = "relate";

    public static readonly SoftwareId PackageId = new("relatedb", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "RelateDB Property Graph",
        Description = "Embedded RelateDB Cypher 25 property graph implementing IGraphDatabase and IMemoryGraph.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(RelateSoftware),
        NeuronTypes = [typeof(RelateGraph)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IGraphDatabase).Assembly,
        Provides = [new CapabilityId("graph", 1)],
        ProvidedCapabilities = ["data.graph", "memory.graph"],
    };

    public static void BindOptions(RelateOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<RelateNativeStore>();
        services.TryAddSingleton<PostgresGraphFallbackStore>();
        services.TryAddSingleton<IGraphStore, AdaptiveGraphStore>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDataSourceContributor, RelateDataSourceContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, RelateSettingsContributor>());
    }

    public static void MapStudio(WebApplication app, string routePrefix = "/relate")
        => RelateStudioEndpoints.MapStudio(app, routePrefix);
}
