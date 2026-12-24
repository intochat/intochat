using System.Reflection;
using IntoChat.Host.Configuration;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.Kernel;
using IntoChat.Host.Orleans;
using IntoChat.Invocation;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Modules.Configuration;
using IntoChat.UI.Protocol;
using IntoChat.Modules.Options;
using IntoChat.Sandbox.Wire;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.Apps;

public sealed partial class WorkspaceModule
{
    public const string ManifestName = "workspace";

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
        services.AddSingleton<IIncomingGrainCallFilter, ResourceGrantGrainFilter>();
        ConfigureCatalogAndSandbox(services);
        ConfigureShellServices(services, configuration);

        if (ModuleConfiguration.IsEnabled(configuration, ShellHosting.ModuleName)
            && ModuleConfiguration.IsEnabled(configuration, "flutter"))
        {
            ShellHosting.ConfigureServices(services, configuration);
        }

        services.AddNeuronProxies();
        _ = services.AddModuleEndpoints(endpoints =>
        {
            MapEndpoints(endpoints);
            if (ModuleConfiguration.IsEnabled(configuration, ShellHosting.ModuleName)
                && ModuleConfiguration.IsEnabled(configuration, "flutter"))
            {
                ShellHosting.MapEndpoints(endpoints);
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
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
        RuntimeProtocol.Register(BehaviorHostJsonContext.Default);
        RuntimeProtocol.Register(WorkspaceJsonContext.Default);
        RuntimeProtocol.Register(WorkspacePascalJsonContext.Default);
    }

    private static void ConfigureCatalogAndSandbox(IServiceCollection services)
    {
        services.TryAddSingleton(FeatureCatalog.From);
        services.TryAddSingleton<IHostedAppTypes>(static sp => sp.GetRequiredService<FeatureCatalog>());
        services.TryAddSingleton<FeatureLoader>();
        services.TryAddSingleton<IBehaviorScriptCompiler>(static sp =>
            IBehaviorScriptCompiler.TestDefault ?? new SandboxBridgeBehaviorScriptCompiler(sp.GetService<IConfiguration>()));
        services.TryAddSingleton<ISandboxRuntimeBridge, NullSandboxRuntimeBridge>();
        services.TryAddSingleton<ISandboxSignalForwarder>(static sp => sp.GetRequiredService<ISandboxRuntimeBridge>());
        services.TryAddSingleton<MarketplaceView>();
        services.TryAddSingleton<ICapabilitySatisfaction, ConnectedModuleSatisfaction>();
        services.TryAddSingleton<AppInstaller>();
    }
}
