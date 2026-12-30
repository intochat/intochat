using IntoChat.Software.Files.Contracts;
using IntoChat.Capabilities;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Software.Files.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.Files;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class FilesSoftware : ISoftware<FilesOptions, FilesOptionsValidator>
{
    public const string ManifestName = "files";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    static FilesSoftware()
    {
        HardDenyList.RegisterSegments(".intochat");
    }

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Files",
        Description = "OS File Manager and confined LocalDiskStorage IStorage provider for IntoChat OS.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(FilesSoftware),
        NeuronTypes = [typeof(LocalDiskStorage), typeof(FilesExplorer), typeof(FilesScreen)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IFilesExplorer).Assembly,
        Provides = [new CapabilityId("files", 1), new CapabilityId("storage.local-disk", 1)],
        ProvidedCapabilities = ["files.browse", "files.copy", "storage.local-disk"],
    };

    public static void BindOptions(FilesOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        HardDenyList.RegisterSegments(".intochat");
        RuntimeProtocol.Register(FilesScreenJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(FilesScreen), static () => FilesScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(FilesScreen));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, FilesSettingsContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISoftwareToolContributor, FilesToolContributor>());
    }
}
