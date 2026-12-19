global using DigitalBrain.Neurons;
global using DigitalBrain.Signals;
using System.Reflection;
using DigitalBrain.Brains;
using DigitalBrain.Invocation;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Options;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Packages;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Apps.Spaces;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Modules.Module("apps")]
public sealed partial class AppsModule : DigitalBrain.Modules.Module, IHttpModule
{
    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<AppsOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId("apps")))],
        Secrets: []);

    public static Assembly? Contracts { get; } = typeof(IApp).Assembly;

    static partial void ConfigureShellServices(IServiceCollection services, IConfiguration configuration);
    static partial void MapShellEndpoints(IEndpointRouteBuilder endpoints);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        RegisterProtocols();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IIncomingGrainCallFilter, MarketplaceWriteGuard>();
        if (!services.Any(static d => d.ServiceType == typeof(CompiledAppsRegistration)
            && d.ImplementationInstance is CompiledAppsRegistration reg && reg.Assembly == typeof(AppsModule).Assembly))
        {
            services.AddSingleton(new CompiledAppsRegistration(typeof(AppsModule).Assembly));
        }

        ConfigureCatalogAndSandbox(services);
        ConfigureInstallationsAndLifecycle(services);
        ConfigureShellServices(services, configuration);
        services.AddNeuronProxies();
    }

    private static void RegisterProtocols()
    {
        RuntimeProtocol.Register(CatalogContractsJson.Default);
        RuntimeProtocol.Register(CodebaseSessionJsonContext.Default);
        RuntimeProtocol.Register(FilesBrowserJsonContext.Default);
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
        RuntimeProtocol.Register(PackageJsonContext.Default);
        RuntimeProtocol.Register(BehaviorHostJsonContext.Default);
        RuntimeProtocol.Register(WorkspaceJsonContext.Default);
        RuntimeProtocol.Register(WorkspacePascalJsonContext.Default);
        RuntimeProtocol.Register(InstallationJsonContext.Default);
        RuntimeProtocol.Register(HandleLandingJsonContext.Default);
        RuntimeProtocol.Register(SpaceHttpJsonContext.Default);
        RuntimeProtocol.Register(SpaceSkillBundleJsonContext.Default);
    }

    private static void ConfigureCatalogAndSandbox(IServiceCollection services)
    {
        services.TryAddSingleton(FeatureCatalog.From);
        services.TryAddSingleton<ICompiledApps, CompiledAppsList>();
        services.TryAddSingleton<IHostedAppTypes, CatalogHostedAppTypes>();
        services.TryAddSingleton<FeatureLoader>();
        services.TryAddSingleton<IBehaviorScriptCompiler>(static sp =>
            sp.GetService<IRoslynSandboxBridge>() is { } bridge
                ? new SandboxBridgeBehaviorScriptCompiler(bridge)
                : IBehaviorScriptCompiler.TestDefault ?? new SandboxBridgeBehaviorScriptCompiler(sp.GetRequiredService<IRoslynSandboxBridge>()));
        services.TryAddSingleton<ISandboxRuntimeBridge, NullSandboxRuntimeBridge>();
        services.AddBuiltIn<IWorkspaceSandbox, ISandboxRuntimeBridge>(static sp => sp.GetRequiredService<ISandboxRuntimeBridge>());
        services.TryAddSingleton<WorkspaceSandboxRouter>();
        services.TryAddSingleton<MarketplaceView>();
        services.TryAddSingleton<IHandleLandingRenderer, MarketplaceHandleLandingRenderer>();
        services.TryAddSingleton<ICapabilitySatisfaction, ConnectedModuleSatisfaction>();
        services.TryAddSingleton<AppInstaller>();
    }

    private static void ConfigureInstallationsAndLifecycle(IServiceCollection services)
    {
        services.TryAddSingleton<ICapabilityCas>(sp => new BrainCasStoreAdapter(sp.GetService<DigitalBrain.State.IBrainCasStore>()));
        services.TryAddSingleton<ICapabilityCatalog>(sp => new MarketplaceCatalog(sp.GetRequiredService<MarketplaceView>(), sp.GetRequiredService<FeatureCatalog>()));
        services.TryAddSingleton<ICapabilityConsentPolicy>(_ => DigestConsentPolicy.Instance);
        services.TryAddSingleton<ICapabilityCompiler, NoOpCapabilityCompiler>();
        services.TryAddSingleton<ICapabilityCheck, NoCapabilityCheck>();
        services.TryAddSingleton<InstallationService>(sp => new InstallationService(
            sp.GetRequiredService<IInstallationStore>(),
            sp.GetRequiredService<ICapabilityCatalog>(),
            sp.GetRequiredService<ICapabilityCas>(),
            sp.GetRequiredService<ICapabilityConsentPolicy>(),
            sp.GetRequiredService<ICapabilityCompiler>(),
            sp.GetRequiredService<ICapabilityCheck>(),
            sp.GetService<TimeProvider>()));
        services.TryAddSingleton<IInstallationStore, InstallationStoreProvider>();
        services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>, FeatureBootLifecycle>();
        services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>, FilesLifecycle>();
    }

    public void Configure(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        MapShellEndpoints(endpoints);
    }
}
