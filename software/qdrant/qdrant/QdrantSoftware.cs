using Qdrant.Software.Qdrant.Contracts;
using IntoChat.Capabilities;
using IntoChat.Sdk.Identity.Access;
using Qdrant.Software.Qdrant.Internal;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Qdrant.Software.Qdrant;

internal sealed class QdrantOptionsValidator : IValidateOptions<QdrantOptions>
{
    public ValidateOptionsResult Validate(string? name, QdrantOptions options)
        => !string.IsNullOrWhiteSpace(options.Collection)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("Qdrant Collection name must be non-empty.");
}

[SoftwarePackage("qdrant", ManifestName, "1.0.0")]
public sealed class QdrantSoftware : ISoftware<QdrantOptions, QdrantOptionsValidator>
{
    public const string ManifestName = "qdrant";

    public static readonly SoftwareId PackageId = new("qdrant", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Qdrant Vector Index",
        Description = "Privacy-preserving Qdrant IVectorIndex storing only vector pointers with zero raw text payloads.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(QdrantSoftware),
        NeuronTypes = [typeof(QdrantIndex)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IVectorIndex).Assembly,
        Provides = [new CapabilityId("vector-index", 1)],
        ProvidedCapabilities = ["memory.vectors.qdrant"],
    };

    public static void BindOptions(QdrantOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDataSourceContributor, QdrantDataSourceContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, QdrantSettingsContributor>());
    }
}
