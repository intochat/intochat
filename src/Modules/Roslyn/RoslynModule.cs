using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class RoslynModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "roslyn";

    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [DigitalBrain.Modules.Setting.Of<RoslynModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => typeof(IRoslyn).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        DigitalBrain.Invocation.RuntimeProtocol.Register(RoslynWireJsonContext.Default);
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<RoslynModuleOptions>()
            .Validate(options => !string.IsNullOrWhiteSpace(options.WorkspaceKey), "Roslyn workspace key must not be empty.")
            .ValidateOnStart();
        services.TryAddSingleton<IRoslynSandboxBridge>(static _ =>
            IRoslynSandboxBridge.TestDefault ?? UnconfiguredRoslynSandboxBridge.Instance);
        services.TryAddSingleton<IDevBoxRoslynEngine, SandboxBridgeDevBoxRoslyn>();
        services.TryAddSingleton<IWorktreeRoslyn, SandboxBridgeWorktreeRoslyn>();
        services.AddHostedService<WorkspaceWarmup>();
    }
}
