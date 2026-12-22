using System.Text.Json.Serialization.Metadata;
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
        _ = services.AddOptions<RoslynModuleOptions>()
            .BindConfiguration(ModuleConfiguration.ModuleOptionsSection(ManifestName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.WorkspaceKey), "Roslyn workspace key must not be empty.")
            .ValidateOnStart();
        services.TryAddSingleton<IRoslynSandboxBridge>(static _ =>
            IRoslynSandboxBridge.TestDefault is { } shared
                ? new NonOwningRoslynSandboxBridge(shared)
                : UnconfiguredRoslynSandboxBridge.Instance);
        services.TryAddSingleton<SandboxBridgeWorktreeRoslyn>();
        services.TryAddSingleton<IDevBoxRoslynEngine>(static sp => sp.GetRequiredService<SandboxBridgeWorktreeRoslyn>());
        services.TryAddSingleton<IWorktreeRoslyn>(static sp => sp.GetRequiredService<SandboxBridgeWorktreeRoslyn>());
        _ = services.AddHostedService<WorkspaceWarmup>();
    }

    private sealed class NonOwningRoslynSandboxBridge(IRoslynSandboxBridge inner) : IRoslynSandboxBridge
    {
        public Task<TResponse> CallRoslynAsync<TRequest, TResponse>(
            string operation,
            TRequest request,
            JsonTypeInfo<TRequest> requestTypeInfo,
            JsonTypeInfo<TResponse> responseTypeInfo,
            CancellationToken ct = default)
            => inner.CallRoslynAsync(operation, request, requestTypeInfo, responseTypeInfo, ct);

        public Task<CompileScriptWireResponse> CompileBehaviorAsync(
            CompileScriptWireRequest request,
            CancellationToken ct = default)
            => inner.CompileBehaviorAsync(request, ct);

        public Task<EvaluateRuleWireResponse> EvaluateRuleAsync(
            EvaluateRuleWireRequest request,
            CancellationToken ct = default)
            => inner.EvaluateRuleAsync(request, ct);

        public Task<VerifySkillWireResponse> VerifySkillAsync(
            VerifySkillWireRequest request,
            CancellationToken ct = default)
            => inner.VerifySkillAsync(request, ct);
    }
}
