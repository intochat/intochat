using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Apps;

[Module("os-apps")]
public sealed class ShippedShellAppsModule : Module
{
    public static ModuleManifest Manifest { get; } = new(Provides: [], Requires: [], Needs: [], Settings: [], Secrets: []);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RegisterServices(services);
        services.AddSingleton(new CompiledAppsRegistration(typeof(ShippedShellAppsModule).Assembly));
    }

    public static void RegisterServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.SoftwareEngineering.Contracts.SweSignalsJsonContext.Default);
        services.AddSingleton(new ShippedExperienceRegistration(IntoChat.CreativeStudio.CreativeStudioExperience.ToExperienceBundle()));
        services.AddSingleton(new ShippedExperienceRegistration(IntoChat.OS.Apps.RemoveBackground.RemoveBackgroundExperience.ToExperienceBundle()));
        services.AddSingleton(new ShippedExperienceRegistration(IntoChat.SoftwareEngineering.SoftwareEngineeringExperience.ToExperienceBundle()));
        IntoChat.OS.Apps.Skills.ShippedSkillCatalog.Register(services);
        services.AddSingleton<IDefaultBehaviorSeeder, ShippedInoBehaviorSeeder>();
        services.AddSingleton<IntoChat.OS.Modules.Behaviors.ISkillVerifier, CreatorSkillVerifier>();
        services.AddEgressClient(
            IntoChat.OS.Modules.Apps.ArtCraftWasmBundleManager.EgressClientName,
            EgressPolicy.Public);
    }

    private sealed class ShippedInoBehaviorSeeder(ILogger<ShippedInoBehaviorSeeder>? logger = null) : IDefaultBehaviorSeeder
    {
        private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ShippedInoBehaviorSeeder>.Instance;

        public Task EnsureMountedAsync(
            IBehaviorHost host,
            CancellationToken ct = default,
            Func<string, IntoChat.OS.Modules.Behaviors.ISkill?>? skillResolver = null)
            => InoBehaviorScripts.EnsureDefaultBehaviorsMountedAsync(host, ct, skillResolver, _logger);
    }
}
