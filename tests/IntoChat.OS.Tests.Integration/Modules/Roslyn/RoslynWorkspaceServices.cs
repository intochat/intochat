using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Tests.Integration.Modules.Roslyn;

// The workspace services RoslynModule registers, without a solution to open or a warmup to run.
internal static class RoslynWorkspaceServices
{
    public static IServiceCollection AddRoslynWorkspace(this IServiceCollection services)
    {
        services.AddLogging();
        services.AddOptions<RoslynModuleOptions>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IRoslynSandboxBridge>(static sp => new SandboxRoslynHost(
            options: sp.GetService<Microsoft.Extensions.Options.IOptions<RoslynModuleOptions>>(),
            clock: sp.GetService<TimeProvider>(),
            loggerFactory: sp.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()));
        return services;
    }
}
