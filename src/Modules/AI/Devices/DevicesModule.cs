using System.Reflection;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Devices.Runtimes.FoundryLocal;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;
using IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;
using IntoChat.OS.Modules.Devices.Voice;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Integrations;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Devices;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class DevicesModule : DigitalBrain.Modules.Module, IHttpModule
{
    internal const string ManifestName = "devices";

    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<DevicesOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static Assembly? Contracts => typeof(IDevice).Assembly;

    public void Configure(IEndpointRouteBuilder endpoints)
    {
        DevicesEndpoints.Map(endpoints);
        EnrollmentEdgeEndpoints.Map(endpoints);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddLogging();

        var section = configuration.GetSection(ModuleConfiguration.ModuleOptionsSection(ManifestName));
        var isCloudOnly = string.Equals(
            IntoChatOSNames.CanonicalTopology(configuration[IntoChatOSNames.TopologyKey]),
            IntoChatOSNames.TopologyCloud,
            StringComparison.Ordinal);

        ConfigureDevicesOptions(services, configuration, section, isCloudOnly);
        RegisterProtocols();
        RegisterLinkServices(services, configuration);
        RegisterRuntimeServices(services, configuration, section, isCloudOnly);
    }

    private static void ConfigureDevicesOptions(IServiceCollection services, IConfiguration configuration, IConfigurationSection section, bool isCloudOnly)
    {
        services.AddOptions<DevicesOptions>()
            .Bind(section)
            .PostConfigure(options => ApplyTopologyAndPathDefaults(options, configuration, section, isCloudOnly))
            .Validate(static options => { options.Validate(); return true; })
            .ValidateOnStart();
    }

    private static void ApplyTopologyAndPathDefaults(DevicesOptions options, IConfiguration configuration, IConfigurationSection section, bool isCloudOnly)
    {
        if (isCloudOnly)
        {
            if (string.IsNullOrWhiteSpace(section["Ollama:Enabled"])) { options.Ollama.Enabled = false; }
            if (string.IsNullOrWhiteSpace(section["FoundryLocal:Enabled"])) { options.FoundryLocal.Enabled = false; }
            if (string.IsNullOrWhiteSpace(section["SherpaOnnx:Enabled"])) { options.SherpaOnnx.Enabled = false; }
            if (string.IsNullOrWhiteSpace(section["LlamaCpp:Enabled"])) { options.LlamaCpp.Enabled = HasLocalLlamaCppModels(configuration, options.LlamaCpp.ModelDirectory); }
            if (string.IsNullOrWhiteSpace(section["Compute:AllowClientCodeSandbox"])) { options.Compute.AllowClientCodeSandbox = false; }
        }

        if (!OperatingSystem.IsWindows() && string.IsNullOrWhiteSpace(section["FoundryLocal:Enabled"]))
        {
            options.FoundryLocal.Enabled = false;
        }

        ApplyDirectoryDefaults(options, configuration);
    }

    private static void ApplyDirectoryDefaults(DevicesOptions options, IConfiguration configuration)
    {
        if (!string.IsNullOrWhiteSpace(options.SherpaOnnx.ModelDirectory)
            && !string.IsNullOrWhiteSpace(options.LlamaCpp.ModelDirectory)
            && !string.IsNullOrWhiteSpace(options.LlamaCpp.BinaryDirectory))
        {
            return;
        }

        var home = ResolveStateHomePath(configuration);
        if (string.IsNullOrWhiteSpace(options.SherpaOnnx.ModelDirectory)) { options.SherpaOnnx.ModelDirectory = Path.Combine(home, "models", "sherpa-onnx"); }
        if (string.IsNullOrWhiteSpace(options.LlamaCpp.ModelDirectory)) { options.LlamaCpp.ModelDirectory = Path.Combine(home, "models", "llama-cpp"); }
        if (string.IsNullOrWhiteSpace(options.LlamaCpp.BinaryDirectory)) { options.LlamaCpp.BinaryDirectory = Path.Combine(home, "runtimes", "llama-cpp"); }
    }

    private static void RegisterProtocols()
    {
        DigitalBrain.Invocation.RuntimeProtocol.Register(DevicesJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(EngineeringJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(DeviceEnrollmentJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(DeviceWireJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(DeviceLinkJson.Default);
    }

    private static void RegisterLinkServices(IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IMachineKeyProtector>(sp => ResolveMachineKeyProtector(sp, configuration));
        services.TryAddSingleton(sp => new DeviceCredentials(
            sp.GetRequiredService<IMachineKeyProtector>(),
            Path.Combine(ResolveStateHomePath(sp.GetService<IConfiguration>() ?? configuration), "devices", "link.bin")));
        services.AddHttpClient("devices.cloud", static client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.TryAddSingleton(static sp => new CloudClient(sp.GetRequiredService<IHttpClientFactory>().CreateClient("devices.cloud"), sp.GetRequiredService<DeviceCredentials>(), sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IDeviceLinkCredentialsProvider>(static sp => new DeviceLinkCredentialsProvider(sp.GetRequiredService<DeviceCredentials>(), sp.GetRequiredService<CloudClient>(), sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(static sp => new CloudBrainRelayClient(sp.GetRequiredService<IHttpClientFactory>().CreateClient("devices.cloud"), sp.GetRequiredService<CloudClient>(), sp.GetRequiredService<DeviceCredentials>(), sp.GetService<IServiceAssertionSigner>(), sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IDeviceEnrollmentRedeemer, DeviceEnrollmentRedeemer>();
        services.TryAddSingleton<IPendingDeviceEnrollmentStore>(static sp => new PendingDeviceEnrollmentStore(sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(static sp => new RelayDeviceChatRoute(sp.GetRequiredService<ICloudBrainRelayClient>(), sp.GetRequiredService<DigitalBrain.Identity.Local.Machine.MachineId>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<RelayDeviceChatRoute>>()));
        services.TryAddSingleton<IDeviceChatRoute>(static sp => sp.GetRequiredService<RelayDeviceChatRoute>());
        services.TryAddSingleton<ICloudBrainRelayClient>(static sp => sp.GetRequiredService<CloudBrainRelayClient>());
        services.TryAddSingleton<IIntegrationCloudBroker>(static sp => new CloudIntegrationBroker(sp.GetRequiredService<CloudClient>(), sp.GetRequiredService<DeviceCredentials>()));
        services.TryAddSingleton<IRemoteSynapseTunnel>(static sp => sp.GetRequiredService<CloudBrainRelayClient>());
        services.TryAddSingleton<IConnectedComputeTransport>(static sp => new RelayConnectedComputeTransport(sp.GetRequiredService<ICloudBrainRelayClient>(), sp.GetRequiredService<IRemoteSynapseTunnel>(), sp.GetService<IOptionsMonitor<DevicesOptions>>(), sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IConnectedComputeRouter>(static sp => new ConnectedComputeRouter(sp.GetRequiredService<ICloudBrainRelayClient>(), sp.GetRequiredService<DigitalBrain.Identity.Local.Machine.MachineId>(), sp.GetService<IOptionsMonitor<DevicesOptions>>(), sp.GetRequiredService<TimeProvider>(), sp.GetService<IConnectedComputeTransport>(), sp.GetRequiredService<ILogger<ConnectedComputeRouter>>()));
        RegisterConsentAndResourceServices(services);
    }

    private static void RegisterConsentAndResourceServices(IServiceCollection services)
    {
        services.TryAddSingleton<ClientCodeSandboxConsentStore>(static sp =>
        {
            var compute = sp.GetService<IOptionsMonitor<DevicesOptions>>()?.CurrentValue.Compute;
            return new ClientCodeSandboxConsentStore(
                compute?.AllowClientCodeSandbox ?? ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform(),
                compute?.AllowConnectedEngineering ?? ClientComputeConsentPolicy.DefaultAllowConnectedEngineeringForCurrentPlatform());
        });
        services.TryAddSingleton<IClientCodeSandboxConsent>(static sp => sp.GetRequiredService<ClientCodeSandboxConsentStore>());
        services.TryAddSingleton<IClientResourceConsent>(static sp => sp.GetRequiredService<ClientCodeSandboxConsentStore>());
        services.TryAddSingleton<IClientEngineeringConsent>(static sp => sp.GetRequiredService<ClientCodeSandboxConsentStore>());
        services.TryAddSingleton<ILocalPcResourceExecutor>(static sp => new LocalPcResourceExecutor(
            sp.GetRequiredService<DigitalBrain.Identity.Local.Machine.MachineId>(),
            sp.GetRequiredService<IClientResourceConsent>(),
            sp.GetService<IConsentedFolderRootProvider>(),
            logger: sp.GetRequiredService<ILogger<LocalPcResourceExecutor>>()));
    }

    private static void RegisterRuntimeServices(IServiceCollection services, IConfiguration configuration, IConfigurationSection section, bool isCloudOnly)
    {
        services.TryAddSingleton<DeviceInstaller>();
        services.AddHostedService(static sp => sp.GetRequiredService<DeviceInstaller>());
        services.TryAddSingleton<DeviceWorker>();
        services.AddHostedService(static sp => sp.GetRequiredService<DeviceWorker>());
        services.AddHttpClient("devices.ollama", static client => client.Timeout = Timeout.InfiniteTimeSpan).ConfigurePrimaryHttpMessageHandler(static () => OllamaRuntime.CreateHttpHandler());
        services.AddHttpClient("devices.openai-compat");
        services.AddHttpClient(SherpaOnnxRuntime.HttpClientName, static client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddEgressClient(LlamaCppRuntime.DownloadHttpClientName, EgressPolicy.Public).ConfigureHttpClient(static client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddEgressClient(LlamaCppRuntime.ProbeHttpClientName, EgressPolicy.LoopbackAllowed).ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromSeconds(5));

        var initial = section.Get<DevicesOptions>() ?? new DevicesOptions();
        ApplyTopologyAndPathDefaults(initial, configuration, section, isCloudOnly);
        RegisterEnabledRuntimes(services, initial);
    }

    private static void RegisterEnabledRuntimes(IServiceCollection services, DevicesOptions initial)
    {
        if (initial.Ollama.Enabled) { RegisterOllama(services); }
        if (initial.FoundryLocal.Enabled) { RegisterFoundryLocal(services); }
        if (initial.SherpaOnnx.Enabled) { RegisterSherpaOnnx(services); }
        if (initial.LlamaCpp.Enabled) { RegisterLlamaCpp(services); }
        RegisterAttachedRuntimes(services, initial);
    }

    private static void RegisterOllama(IServiceCollection services)
        => services.AddSingleton<ILocalRuntime>(static sp => new OllamaRuntime(sp.GetRequiredService<IHttpClientFactory>().CreateClient("devices.ollama"), sp.GetRequiredService<IOptionsMonitor<DevicesOptions>>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<OllamaRuntime>>()));

    private static void RegisterFoundryLocal(IServiceCollection services)
    {
        services.TryAddSingleton<IFoundryLocalApi, SdkFoundryLocalApi>();
        services.TryAddSingleton<FoundryLocalHost>();
        services.AddSingleton<ILocalRuntime>(static sp => new FoundryLocalRuntime(sp.GetRequiredService<FoundryLocalHost>(), sp.GetService<IHardwareProbe>(), sp.GetRequiredService<ILogger<FoundryLocalRuntime>>()));
    }

    private static void RegisterSherpaOnnx(IServiceCollection services)
    {
        services.TryAddSingleton<SherpaOnnxRuntime>();
        services.AddSingleton<ILocalRuntime>(static sp => sp.GetRequiredService<SherpaOnnxRuntime>());
        services.TryAddSingleton<IVoiceActivityDetector>(static sp => sp.GetRequiredService<SherpaOnnxRuntime>());
    }

    private static void RegisterLlamaCpp(IServiceCollection services)
    {
        services.TryAddSingleton<LlamaCppProcessHost, ManagedLlamaCppProcessHost>();
        services.TryAddSingleton<LlamaCppRuntime>(static sp => new LlamaCppRuntime(sp.GetRequiredService<IOptionsMonitor<DevicesOptions>>(), sp.GetRequiredService<LlamaCppProcessHost>(), sp.GetService<IHardwareProbe>(), sp.GetRequiredService<IEgress>(), sp.GetRequiredService<ILogger<LlamaCppRuntime>>()));
        services.AddSingleton<ILocalRuntime>(static sp => sp.GetRequiredService<LlamaCppRuntime>());
    }

    private static void RegisterAttachedRuntimes(IServiceCollection services, DevicesOptions initial)
    {
        foreach (var (name, entry) in initial.Attach)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Url)) { continue; }
            var runtimeName = name;
            var endpoint = DevicesOptions.ValidateHttpUrl(entry.Url, $"Attach['{runtimeName}'].Url");
            services.AddSingleton<ILocalRuntime>(sp => new OpenAiCompatRuntime(runtimeName, endpoint, sp.GetRequiredService<IHttpClientFactory>().CreateClient("devices.openai-compat"), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<OpenAiCompatRuntime>>()));
        }
    }

    private static IMachineKeyProtector ResolveMachineKeyProtector(IServiceProvider sp, IConfiguration configuration)
    {
        var config = sp.GetService<IConfiguration>() ?? configuration;
        var isSovereign = IntoChatOSNames.IsSovereignTopology(config[IntoChatOSNames.TopologyKey]);
        if (sp.GetService<IMasterKeyCustody>() is { } custody)
        {
            return new CustodyBackedMachineKeyProtector(custody, allowLegacyUnsealedFallback: !isSovereign);
        }

        return isSovereign
            ? throw new InvalidOperationException("Sovereign OS requires an active hardware IMasterKeyCustody before constructing IMachineKeyProtector.")
            : MachineKeyProtectors.ForCurrentPlatform();
    }

    private static string ResolveStateHomePath(IConfiguration configuration)
        => configuration[IntoChatOSNames.HomeKey] is { Length: > 0 } configured && !string.Equals(configured.Trim(), ":memory:", StringComparison.OrdinalIgnoreCase)
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");

    internal static bool HasLocalLlamaCppModels(IConfiguration configuration, string? configuredModelDirectory)
    {
        var modelDir = !string.IsNullOrWhiteSpace(configuredModelDirectory)
            ? configuredModelDirectory
            : Path.Combine(ResolveStateHomePath(configuration), "models", "llama-cpp");
        return Directory.Exists(modelDir) && Directory.EnumerateFiles(modelDir, "*.gguf", SearchOption.AllDirectories).Any();
    }
}
