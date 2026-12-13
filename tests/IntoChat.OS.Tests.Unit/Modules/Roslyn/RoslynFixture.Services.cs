using IntoChat.OS.Sandbox.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Microsoft.Roslyn.Tests;

public sealed partial class RoslynFixture
{
    // The workspace services the module registers, without a solution to open.
    private static void ConfigureBoth(IServiceCollection services)
    {
        services.AddLogging();
        services.AddOptions<RoslynModuleOptions>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IRoslynSandboxBridge>(static sp => new SandboxRoslynHost(
            options: sp.GetService<global::Microsoft.Extensions.Options.IOptions<RoslynModuleOptions>>(),
            clock: sp.GetService<TimeProvider>(),
            loggerFactory: sp.GetService<global::Microsoft.Extensions.Logging.ILoggerFactory>()));
    }
}
