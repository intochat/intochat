using IntoChat.OS.Capabilities.Http;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.CreativeStudio;

[IntoChat.OS.Modules.Module(ManifestName)]
public sealed class CreativeStudioModule : IntoChat.OS.Modules.Module
{
    internal const string ManifestName = "creative-studio";

    public static IntoChat.OS.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => typeof(CreativeStudioModule).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        StudioSkillRegistration.Register(services, CreativeStudioSkill.Bundle);
        _ = services.AddEgressClient(ArtCraftWasmBundleManager.EgressClientName, EgressPolicy.Public);
        if (!services.Any(static d => d.ServiceType == typeof(CompiledAppsRegistration)
            && d.ImplementationInstance is CompiledAppsRegistration reg && reg.Assembly == typeof(CreativeStudioModule).Assembly))
        {
            _ = services.AddSingleton(new CompiledAppsRegistration(typeof(CreativeStudioModule).Assembly));
        }
    }
}
