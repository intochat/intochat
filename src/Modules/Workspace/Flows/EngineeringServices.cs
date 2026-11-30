using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

// The engineering stack EngineerFlow and the Paired-PC executor are built from. Everything is TryAdd, so a host or a fact
// that registered its own worktree or verifier first keeps it (any workspace sandbox answers before
// the built-in build of its location); a harness registered as IEngineeringHarness
// replaces the built-in harness of its kind in EngineeringHarnesses.
internal static class EngineeringServices
{
    public static IServiceCollection AddEngineering(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IWorkTree, WorkTreeService>();
        // Coders, builds and tests run through the Host confinement seam; the silo registers the same runner.
        services.TryAddSingleton<IConfinedProcessRunner>(static sp =>
            ConfinedProcessRunners.ForCurrentPlatform(sp.GetService<ILoggerFactory>()));
        services.TryAddSingleton<IWorktreeRoslyn>(UnavailableWorktreeRoslyn.Instance);
        services.TryAddSingleton(static sp => EngineerSpecialistOptions.Bind(sp.GetService<global::Microsoft.Extensions.Configuration.IConfiguration>()));
        services.TryAddSingleton<EngineeringHarnesses>();
        services.TryAddSingleton<IEngineerPlanner, EngineerPlanner>();
        services.AddBuiltIn<IWorkspaceSandbox, EngineerBuildVerifier>();
        services.TryAddSingleton<WorkspaceSandboxRouter>();
        services.AddHttpClient(LiveHttpProber.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.TryAddSingleton<ILiveVerifier, EngineerLiveVerifier>();
        services.TryAddSingleton<IntoChat.OS.Modules.Devices.ILocalEngineeringExecutor, LocalConnectedEngineeringExecutor>();
        return services;
    }
}
