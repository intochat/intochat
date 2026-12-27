using IntoChat.Invocation;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Gallery.Contracts;
using IntoChat.Software.Gallery.Internal;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Gallery;

public sealed class GalleryOptions
{
    [Range(1, 10000)]
    public int MaxIndexedItems { get; set; } = 2000;
}

[OptionsValidator]
internal sealed partial class GalleryOptionsValidator : IValidateOptions<GalleryOptions>;

[SoftwarePackage("intochat", "gallery", "1.0.0")]
public sealed class GallerySoftware : ISoftware<GalleryOptions, GalleryOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("intochat", "gallery");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(GallerySoftware),
        NeuronTypes = [typeof(MediaGallery), typeof(GalleryScreen)],
        ContractsAssembly = typeof(IMediaGallery).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "Gallery",
        Description = "Multi-mount reactive media gallery with ArtCraft studio launch intents.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        ProvidedCapabilities = ["gallery@1"],
    };

    public static void BindOptions(GalleryOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RuntimeProtocol.Register(GalleryScreenJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(GalleryScreen), static () => GalleryScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(GalleryScreen));
        services.AddScreen<GalleryScreen>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, GallerySettingsContributor>());
    }
}
