using IntoChat.OS.Modules.ArtCraft.Backends;
using IntoChat.OS.Modules.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.ArtCraft;

public static class ArtCraftHosting
{
    public const string ManifestName = "artcraft";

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
