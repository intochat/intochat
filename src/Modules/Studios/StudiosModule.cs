using IntoChat.CreativeStudio;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.Capabilities.Http;
using IntoChat.OS.Invocation;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Apps;
using IntoChat.SoftwareEngineering;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Studios;

[Module(ManifestName)]
public sealed partial class StudiosModule : IModule
{
    public const string ManifestName = "studios";

    static StudiosModule() => RuntimeProtocol.Register(SweSignalsJsonContext.Default);

    private static ModuleDescriptor ConfigureDescriptor(ModuleDescriptor descriptor)
        => descriptor with
        {
            ContractsAssembly = typeof(StudiosModule).Assembly,
            SubModuleIds = ["creative-studio", "markdraw", "software-engineering"],
        };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RuntimeProtocol.Register(SweSignalsJsonContext.Default);
        StudioSkillRegistration.Register(services, CreativeStudioSkill.Bundle);
        StudioSkillRegistration.Register(services, SoftwareEngineeringSkill.Bundle);
        _ = services.AddEgressClient(ArtCraftWasmBundleManager.EgressClientName, EgressPolicy.Public);
    }
}
