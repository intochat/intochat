using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Modules.ArtCraft.Backends;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.ArtCraft;

[Module(ManifestName)]
public sealed class ArtCraftModule : Module, Host.Modules.IOsModule
{
    internal const string ManifestName = "artcraft";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<ArtCraftModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static bool RequiresContainer => true;
    bool Host.Modules.IOsModule.RequiresContainer => RequiresContainer;

    public static System.Reflection.Assembly? Contracts => typeof(IArtCraftStudio).Assembly;
    System.Reflection.Assembly? Host.Modules.IOsModule.Contracts => Contracts;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IProcess3dCommandRunner>(OsProcess3dCommandRunner.Instance);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStudio3dBackend, ScultaMcp3dBackend>(
            static sp => new ScultaMcp3dBackend(
                sp.GetService<IProcess3dCommandRunner>(),
                sp.GetService<IStudio3dDocumentSink>(),
                timeProvider: sp.GetService<TimeProvider>())));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStudio3dBackend, BlenderCompartmentBackend>(
            static sp => new BlenderCompartmentBackend(
                sp.GetService<IProcess3dCommandRunner>(),
                sp.GetService<IStudio3dDocumentSink>(),
                timeProvider: sp.GetService<TimeProvider>())));
    }
}
