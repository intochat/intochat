using DigitalBrain.Modules;
using IntoChat.OS.Modules.Apps;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.SoftwareEngineering;

/// <summary>Software Engineering component module registering role workbenches and the Software Engineering Experience Pack.</summary>
[DigitalBrain.Modules.Module(ManifestName)]
public sealed class SoftwareEngineeringModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "software-engineering";

    static SoftwareEngineeringModule()
    {
        DigitalBrain.Invocation.RuntimeProtocol.Register(SweSignalsJsonContext.Default);
    }

    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => typeof(SoftwareEngineeringModule).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        DigitalBrain.Invocation.RuntimeProtocol.Register(SweSignalsJsonContext.Default);
        services.AddSingleton(new CompiledAppsRegistration(typeof(SoftwareEngineeringModule).Assembly));
        services.AddSingleton(new ShippedExperienceRegistration(SoftwareEngineeringExperience.ToExperienceBundle()));
    }
}
