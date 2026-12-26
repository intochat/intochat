using ArtCraft.Software.Suite.Contracts;
using ArtCraft.Software.Suite.Internal;
using ArtCraft.Software.Suite.Internal.Codecs;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace ArtCraft.Software.Suite;

public sealed class ArtCraftOptions
{
    public TimeSpan DomToolTimeout { get; set; } = TimeSpan.FromSeconds(30);
}

internal sealed class ArtCraftOptionsValidator : IValidateOptions<ArtCraftOptions>
{
    public ValidateOptionsResult Validate(string? name, ArtCraftOptions options)
        => options.DomToolTimeout > TimeSpan.Zero
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("DomToolTimeout must be positive.");
}

[SoftwarePackage("artcraft", "suite", "1.0.0")]
public sealed class ArtCraftSuiteSoftware : ISoftware<ArtCraftOptions, ArtCraftOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("artcraft", "suite");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(ArtCraftSuiteSoftware),
        NeuronTypes = [typeof(ArtCraftStudio), typeof(GridCraftScreen)],
        ContractsAssembly = typeof(IArtCraftStudio).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "ArtCraft Suite",
        Description = "18 clean-room ArtCraft creative, office & CAD studios with 3-tier execution (WebView2/WASM, *-cli MCP, embedded IStorageMounts codecs).",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        ProvidedCapabilities = ["artcraft.suite@1"],
    };

    public static void BindOptions(ArtCraftOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IArtCraftCodecRegistry, ArtCraftCodecRegistry>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISoftwareToolContributor, GridCraftToolContributor>());
    }
}
