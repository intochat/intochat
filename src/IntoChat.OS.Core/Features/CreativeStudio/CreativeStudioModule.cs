using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.CreativeStudio;

/// <summary>Creative Studio component module registering the unified studio screen and Experience Pack.</summary>
[DigitalBrain.Modules.Module(ManifestName)]
public sealed class CreativeStudioModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "creative-studio";

    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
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
        services.AddSingleton(new CompiledAppsRegistration(typeof(CreativeStudioModule).Assembly));
        services.AddSingleton(new ShippedExperienceRegistration(CreativeStudioExperience.ToExperienceBundle()));
        services.AddEgressClient(ArtCraftWasmBundleManager.EgressClientName, EgressPolicy.Public);
    }
}
