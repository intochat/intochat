using DigitalBrain.Invocation;
using DigitalBrain.Modules;
using IntoChat.Features.Studios.Shared;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.SoftwareEngineering;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class SoftwareEngineeringModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "software-engineering";

    static SoftwareEngineeringModule()
    {
        RuntimeProtocol.Register(SweSignalsJsonContext.Default);
    }

    public static ModuleManifest Manifest { get; } = new(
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
        RuntimeProtocol.Register(SweSignalsJsonContext.Default);
        StudioSkillRegistration.Register(services, SoftwareEngineeringSkill.Bundle);
    }
}
