global using IntoChat.OS.Neurons;
global using IntoChat.OS.Signals;
using System.Reflection;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Host.Orleans;
using IntoChat.OS.Invocation;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Packages;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using IntoChat.OS.Modules.Options;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Apps;

[IntoChat.OS.Modules.Module(ManifestName)]
public sealed partial class WorkspaceModule : IModule
{
    public const string ManifestName = "workspace";

    public static Assembly? Contracts { get; } = typeof(IApp).Assembly;

    static partial void ConfigureShellServices(IServiceCollection services, IConfiguration configuration);
    static partial void MapShellEndpoints(IEndpointRouteBuilder endpoints);

    private static ModuleDescriptor ConfigureDescriptor(ModuleDescriptor descriptor)
        => descriptor with
        {
            ContractsAssembly = Contracts,
            SubModuleIds = ["apps", "devbox", "diagnostics", "flutter", "ui"],
            Settings =
            [
                Setting.Of<AppsOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId("apps"))),
                Setting.Of<FlutterModuleOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId("flutter"))),
            ],
        };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        RegisterProtocols();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IIncomingGrainCallFilter, MarketplaceWriteGuard>();
        ConfigureCatalogAndSandbox(services);
        ConfigureInstallationsAndLifecycle(services);
        ConfigureShellServices(services, configuration);
        if (LocalRunDefaults.IsEnabled(configuration, DevBoxHosting.ManifestName))
        {
            DevBoxHosting.ConfigureServices(services, configuration);
        }

        if (LocalRunDefaults.IsEnabled(configuration, FlutterHosting.ModuleName))
        {
            FlutterHosting.ConfigureServices(services, configuration);
        }

        services.AddNeuronProxies();
        _ = services.AddModuleEndpoints(endpoints =>
        {
            MapEndpoints(endpoints);
            if (LocalRunDefaults.IsEnabled(configuration, FlutterHosting.ModuleName))
            {
                FlutterHosting.MapEndpoints(endpoints);
            }
        });
    }

    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        MapShellEndpoints(endpoints);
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
        services.TryAddSingleton<ICapabilityCas>(sp => new BrainCasStoreAdapter(sp.GetService<IntoChat.OS.State.IBrainCasStore>()));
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
    }
}
