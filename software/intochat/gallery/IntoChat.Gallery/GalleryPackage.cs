using IntoChat.Apps.MediaGallery;
using IntoChat.Gallery.Contracts;
using IntoChat.Marketplace.Contracts;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Gallery;

[SoftwarePackage("intochat", "gallery", "1.0.0")]
public sealed class GalleryPackage : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("intochat", "gallery");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "1.0.0")
    {
        SoftwareType = typeof(GalleryPackage),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(GalleryContractMarker).Assembly,
        Title = "IntoChat Media Gallery",
        Description = "Workspace media browser with one-click handoff into ArtCraft studios.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ScreenPackageRegistry.Register(typeof(MediaGalleryApp), static () => MediaGalleryApp.Bundle);
    }
}
