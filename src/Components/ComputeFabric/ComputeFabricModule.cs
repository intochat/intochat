using System.Net;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.ComputeFabric.Domain;
using IntoChat.ComputeFabric.Domain.Backends;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.ComputeFabric;

public sealed class ComputeFabricOptions : IModuleOptions
{
    [Setting("Linux network namespace name isolating local GPU inference processes with zero WAN routes.")]
    public string GpuNamespaceName { get; set; } = "intochat-gpu-ns";

    [Setting("Isolated /30 veth IPv4 address of the GPU inference worker inside intochat-gpu-ns.")]
    public string JailHostIp { get; set; } = "10.254.0.2";

    [Setting("TCP port of the jailed Ollama / llama-server worker inside intochat-gpu-ns.")]
    public int OllamaJailPort { get; set; } = 11435;

    [Setting("TCP port of the jailed NVIDIA PAIR (nvpair) router inside intochat-gpu-ns.")]
    public int NvidiaPairJailPort { get; set; } = 11434;

    [Setting("Read-only verified model weights directory bind-mounted into intochat-gpu-ns.")]
    public string VerifiedModelsDirectory { get; set; } = "/var/lib/intochat/models";

    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(GpuNamespaceName);
        if (!IPAddress.TryParse(JailHostIp, out _))
        {
            throw new ArgumentException($"ComputeFabricOptions.JailHostIp must be an IP literal, got '{JailHostIp}'.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(OllamaJailPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(OllamaJailPort, 65535);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(NvidiaPairJailPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(NvidiaPairJailPort, 65535);
    }
}

[Module(ManifestName)]
public sealed class ComputeFabricModule : Module
{
    public const string ManifestName = IComputeNode.ModuleId;

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<ComputeFabricOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => typeof(IComputeNode).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = ModuleConfiguration.ModuleOptionsSection(ManifestName);
        _ = services.AddOptions<ComputeFabricOptions>().BindConfiguration(section);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<ComputeFabricOptions>>().Value);
        services.TryAddSingleton(sp => CreateTopology(sp.GetRequiredService<ComputeFabricOptions>()));
        RegisterCoreServices(services);
        RegisterEgressAndBackends(services);
    }

    private static GpuJailTopology CreateTopology(ComputeFabricOptions opts)
        => new(
            NamespaceName: opts.GpuNamespaceName,
            JailHostIp: opts.JailHostIp,
            OllamaPort: opts.OllamaJailPort,
            NvidiaPairPort: opts.NvidiaPairJailPort,
            VerifiedModelsReadOnlyPath: opts.VerifiedModelsDirectory);

    private static void RegisterCoreServices(IServiceCollection services)
    {
        services.TryAddSingleton<NvmlAndPowerTelemetryProbe>();
        services.TryAddSingleton<ThermalBatteryGate>();
        services.TryAddSingleton<LocalPriorityScheduler>();
        services.TryAddSingleton(sp => new VoiceCallPreemptionObserver(
            sp.GetRequiredService<LocalPriorityScheduler>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System));
        services.TryAddSingleton<IOwnerVoicePreemptionHook>(sp =>
            new OwnerVoicePreemptionAdapter(sp.GetRequiredService<VoiceCallPreemptionObserver>()));
        services.TryAddSingleton(sp => new GpuNamespaceJailManager(sp.GetRequiredService<IConfinedProcessRunner>()));
        services.TryAddSingleton(sp => new VerifiedModelStore(sp.GetRequiredService<ComputeFabricOptions>().VerifiedModelsDirectory));
    }

    private static void RegisterEgressAndBackends(IServiceCollection services)
    {
        _ = services.AddPinnedEndpointEgressClient(JailedLocalGpuBackend.EgressClientName, sp => ResolveJailEndPoint(sp, isPair: false));
        _ = services.AddPinnedEndpointEgressClient(NvidiaPairClusterBackend.EgressClientName, sp => ResolveJailEndPoint(sp, isPair: true));
        services.TryAddSingleton(sp => new JailedLocalGpuBackend(
            sp.GetRequiredService<GpuNamespaceJailManager>(),
            sp.GetRequiredService<LocalPriorityScheduler>(),
            sp.GetRequiredService<IEgress>(),
            sp.GetRequiredService<GpuJailTopology>(),
            sp.GetServices<ILocalRuntime>()));
        services.TryAddSingleton(sp => new NvidiaPairClusterBackend(
            sp.GetRequiredService<GpuNamespaceJailManager>(),
            sp.GetRequiredService<LocalPriorityScheduler>(),
            sp.GetRequiredService<ThermalBatteryGate>(),
            sp.GetRequiredService<IEgress>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System,
            sp.GetRequiredService<GpuJailTopology>()));
        services.TryAddSingleton(sp => new ComputeFabricMeshExecutor(
            sp.GetRequiredService<LocalPriorityScheduler>(),
            sp.GetRequiredService<ThermalBatteryGate>(),
            sp.GetRequiredService<JailedLocalGpuBackend>()));
        services.TryAddSingleton<IMeshComputeExecutor>(sp => sp.GetRequiredService<ComputeFabricMeshExecutor>());
        services.TryAddSingleton<IStreamingMeshComputeExecutor>(sp => sp.GetRequiredService<ComputeFabricMeshExecutor>());
    }

    private static IPEndPoint ResolveJailEndPoint(IServiceProvider sp, bool isPair)
    {
        var opts = sp.GetRequiredService<ComputeFabricOptions>();
        var ip = OperatingSystem.IsLinux() && File.Exists($"/var/run/netns/{opts.GpuNamespaceName}")
            ? IPAddress.Parse(opts.JailHostIp)
            : IPAddress.Loopback;
        return new IPEndPoint(ip, isPair ? opts.NvidiaPairJailPort : opts.OllamaJailPort);
    }

    private sealed class OwnerVoicePreemptionAdapter(VoiceCallPreemptionObserver observer) : IOwnerVoicePreemptionHook
    {
        public IDisposable BeginSession(string sessionId) => observer.BeginOrRenewCallSession(sessionId);
        public void RenewSession(string sessionId) => observer.RenewLease(sessionId);
    }
}
