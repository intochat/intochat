using System.Reflection;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Devices.Runtimes.FoundryLocal;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;
using IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;
using IntoChat.OS.Modules.Devices.Voice;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;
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

        services.AddOptions<DevicesOptions>()
            .Bind(section)
            .PostConfigure(options =>
            {
                if (isCloudOnly)
                {
                    if (string.IsNullOrWhiteSpace(section["Ollama:Enabled"])) { options.Ollama.Enabled = false; }
                    if (string.IsNullOrWhiteSpace(section["FoundryLocal:Enabled"])) { options.FoundryLocal.Enabled = false; }
                    if (string.IsNullOrWhiteSpace(section["SherpaOnnx:Enabled"])) { options.SherpaOnnx.Enabled = false; }
                    if (string.IsNullOrWhiteSpace(section["LlamaCpp:Enabled"]))
                    {
                        options.LlamaCpp.Enabled = HasLocalLlamaCppModels(configuration, options.LlamaCpp.ModelDirectory);
                    }
                    if (string.IsNullOrWhiteSpace(section["Compute:AllowClientCodeSandbox"])) { options.Compute.AllowClientCodeSandbox = false; }
                }

                // Microsoft.AI.Foundry.Local ships Windows-only native libraries (foundry_local.dll / Microsoft.Windows.AI.MachineLearning.dll);
                // default Enabled = false on non-Windows Linux/ARM64 Sovereign hosts (#904).
                if (!OperatingSystem.IsWindows() && string.IsNullOrWhiteSpace(section["FoundryLocal:Enabled"]))
                {
                    options.FoundryLocal.Enabled = false;
                }

                if (string.IsNullOrWhiteSpace(options.SherpaOnnx.ModelDirectory))
                {
                    var home = StateHome.Resolve(
                        configuration,
                        new RuntimeOptions { HomeKey = IntoChatOSNames.HomeKey, DefaultHomeDirectoryName = ".intochat" }).Path;
                    options.SherpaOnnx.ModelDirectory = Path.Combine(home, "models", "sherpa-onnx");
                }

                if (string.IsNullOrWhiteSpace(options.LlamaCpp.ModelDirectory) || string.IsNullOrWhiteSpace(options.LlamaCpp.BinaryDirectory))
                {
                    var home = StateHome.Resolve(
                        configuration,
                        new RuntimeOptions { HomeKey = IntoChatOSNames.HomeKey, DefaultHomeDirectoryName = ".intochat" }).Path;
                    if (string.IsNullOrWhiteSpace(options.LlamaCpp.ModelDirectory))
                    {
                        options.LlamaCpp.ModelDirectory = Path.Combine(home, "models", "llama-cpp");
                    }
                    if (string.IsNullOrWhiteSpace(options.LlamaCpp.BinaryDirectory))
                    {
                        options.LlamaCpp.BinaryDirectory = Path.Combine(home, "runtimes", "llama-cpp");
                    }
                }
            })
            .Validate(static options =>
            {
                options.Validate();
                return true;
            })
            .ValidateOnStart();

        DigitalBrain.Invocation.RuntimeProtocol.Register(DevicesJson.Default);
        // The engineering wire records left DevicesJson with their move to the Workspace context; same metadata, same place.
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.OS.Modules.Apps.Flows.EngineeringJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(DeviceEnrollmentJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(DeviceWireJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(DeviceLinkJson.Default);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IMachineKeyProtector>(sp =>
        {
            var config = sp.GetService<IConfiguration>() ?? configuration;
            var isSovereign = IntoChatOSNames.IsSovereignTopology(config[IntoChatOSNames.TopologyKey]);
            if (sp.GetService<DigitalBrain.Identity.Local.Custody.IMasterKeyCustody>() is { } custody)
            {
                return new IntoChat.OS.Host.Custody.CustodyBackedMachineKeyProtector(
                    custody,
                    allowLegacyUnsealedFallback: !isSovereign);
            }

            if (isSovereign)
            {
                throw new InvalidOperationException("Sovereign OS requires an active hardware IMasterKeyCustody before constructing IMachineKeyProtector.");
            }

            return MachineKeyProtectors.ForCurrentPlatform();
        });
        services.TryAddSingleton(sp =>
        {
            var home = StateHome.Resolve(
                sp.GetService<IConfiguration>() ?? configuration,
                sp.GetService<RuntimeOptions>() ?? new RuntimeOptions { HomeKey = IntoChatOSNames.HomeKey, DefaultHomeDirectoryName = ".intochat" });
            return new DeviceCredentials(
                sp.GetRequiredService<IMachineKeyProtector>(),
                Path.Combine(home.Path, "devices", "link.bin"));
        });
        services.AddHttpClient("devices.cloud", static client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.TryAddSingleton(static sp => new CloudClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("devices.cloud"),
            sp.GetRequiredService<DeviceCredentials>(),
            sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IDeviceLinkCredentialsProvider>(static sp => new DeviceLinkCredentialsProvider(
            sp.GetRequiredService<DeviceCredentials>(),
            sp.GetRequiredService<CloudClient>(),
            sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(static sp => new CloudBrainRelayClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("devices.cloud"),
            sp.GetRequiredService<CloudClient>(),
            sp.GetRequiredService<DeviceCredentials>(),
            sp.GetService<IServiceAssertionSigner>(),
            sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IDeviceEnrollmentRedeemer, DeviceEnrollmentRedeemer>();
        services.TryAddSingleton<IPendingDeviceEnrollmentStore>(static sp => new PendingDeviceEnrollmentStore(
            sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(static sp => new RelayDeviceChatRoute(
            sp.GetRequiredService<ICloudBrainRelayClient>(),
            sp.GetRequiredService<DigitalBrain.Identity.Local.Machine.MachineId>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<RelayDeviceChatRoute>>()));
        services.TryAddSingleton<IDeviceChatRoute>(static sp => sp.GetRequiredService<RelayDeviceChatRoute>());
        services.TryAddSingleton<ICloudBrainRelayClient>(static sp => sp.GetRequiredService<CloudBrainRelayClient>());
        // GitHub and Linear reach IntoChat Cloud through the device link for token refresh and webhook relay registration.
        services.TryAddSingleton<IntoChat.OS.Modules.Integrations.IIntegrationCloudBroker>(static sp => new CloudIntegrationBroker(
            sp.GetRequiredService<CloudClient>(),
            sp.GetRequiredService<DeviceCredentials>()));
        services.TryAddSingleton<IRemoteSynapseTunnel>(static sp => sp.GetRequiredService<CloudBrainRelayClient>());
        services.TryAddSingleton<IConnectedComputeTransport>(static sp => new RelayConnectedComputeTransport(
            sp.GetRequiredService<ICloudBrainRelayClient>(),
            sp.GetRequiredService<IRemoteSynapseTunnel>(),
            sp.GetService<IOptionsMonitor<DevicesOptions>>(),
            sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IConnectedComputeRouter>(static sp => new ConnectedComputeRouter(
            sp.GetRequiredService<ICloudBrainRelayClient>(),
            sp.GetRequiredService<DigitalBrain.Identity.Local.Machine.MachineId>(),
            sp.GetService<IOptionsMonitor<DevicesOptions>>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<IConnectedComputeTransport>(),
            sp.GetRequiredService<ILogger<ConnectedComputeRouter>>()));
        services.TryAddSingleton<ClientCodeSandboxConsentStore>(static sp =>
        {
            var compute = sp.GetService<IOptionsMonitor<DevicesOptions>>()?.CurrentValue.Compute;
            var initialAllow = compute?.AllowClientCodeSandbox
                ?? ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform();
            var initialEngineering = compute?.AllowConnectedEngineering
                ?? ClientComputeConsentPolicy.DefaultAllowConnectedEngineeringForCurrentPlatform();
            return new ClientCodeSandboxConsentStore(initialAllow, initialEngineering);
        });
        services.TryAddSingleton<IClientCodeSandboxConsent>(static sp => sp.GetRequiredService<ClientCodeSandboxConsentStore>());
        services.TryAddSingleton<IClientResourceConsent>(static sp => sp.GetRequiredService<ClientCodeSandboxConsentStore>());
        services.TryAddSingleton<IClientEngineeringConsent>(static sp => sp.GetRequiredService<ClientCodeSandboxConsentStore>());
        services.TryAddSingleton<ILocalPcResourceExecutor>(static sp => new LocalPcResourceExecutor(
            sp.GetRequiredService<DigitalBrain.Identity.Local.Machine.MachineId>(),
            sp.GetRequiredService<IClientResourceConsent>(),
            sp.GetService<IConsentedFolderRootProvider>(),
            logger: sp.GetRequiredService<ILogger<LocalPcResourceExecutor>>()));
        services.TryAddSingleton<IHardwareProbe, HardwareProbe>();
        services.TryAddSingleton<DeviceInstaller>();
        services.AddHostedService(static sp => sp.GetRequiredService<DeviceInstaller>());
        services.TryAddSingleton<DeviceWorker>();
        services.AddHostedService(static sp => sp.GetRequiredService<DeviceWorker>());
        services.AddHttpClient("devices.ollama", static client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(static () => OllamaRuntime.CreateHttpHandler());
        services.AddHttpClient("devices.openai-compat");
        services.AddHttpClient(SherpaOnnxRuntime.HttpClientName, static client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddEgressClient(LlamaCppRuntime.DownloadHttpClientName, EgressPolicy.Public)
            .ConfigureHttpClient(static client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddEgressClient(LlamaCppRuntime.ProbeHttpClientName, EgressPolicy.LoopbackAllowed)
            .ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromSeconds(5));

        var initial = section.Get<DevicesOptions>() ?? new DevicesOptions();
        if (isCloudOnly)
        {
            if (string.IsNullOrWhiteSpace(section["Ollama:Enabled"])) { initial.Ollama.Enabled = false; }
            if (string.IsNullOrWhiteSpace(section["FoundryLocal:Enabled"])) { initial.FoundryLocal.Enabled = false; }
            if (string.IsNullOrWhiteSpace(section["SherpaOnnx:Enabled"])) { initial.SherpaOnnx.Enabled = false; }
            if (string.IsNullOrWhiteSpace(section["LlamaCpp:Enabled"]))
            {
                initial.LlamaCpp.Enabled = HasLocalLlamaCppModels(configuration, initial.LlamaCpp.ModelDirectory);
            }
        }
        if (!OperatingSystem.IsWindows() && string.IsNullOrWhiteSpace(section["FoundryLocal:Enabled"]))
        {
            initial.FoundryLocal.Enabled = false;
        }
        if (initial.Ollama.Enabled)
        {
            services.AddSingleton<ILocalRuntime>(static sp => new OllamaRuntime(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("devices.ollama"),
                sp.GetRequiredService<IOptionsMonitor<DevicesOptions>>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ILogger<OllamaRuntime>>()));
        }

        if (initial.FoundryLocal.Enabled)
        {
            services.TryAddSingleton<IFoundryLocalApi, SdkFoundryLocalApi>();
            services.TryAddSingleton<FoundryLocalHost>();
            services.AddSingleton<ILocalRuntime>(static sp => new FoundryLocalRuntime(
                sp.GetRequiredService<FoundryLocalHost>(),
                sp.GetRequiredService<IHardwareProbe>(),
                sp.GetRequiredService<ILogger<FoundryLocalRuntime>>()));
        }

        if (initial.SherpaOnnx.Enabled)
        {
            services.TryAddSingleton<ISherpaApi, SherpaApi>();
            services.TryAddSingleton<SherpaOnnxRuntime>();
            services.AddSingleton<ILocalRuntime>(static sp => sp.GetRequiredService<SherpaOnnxRuntime>());
            services.TryAddSingleton<IVoiceActivityDetector>(static sp => sp.GetRequiredService<SherpaOnnxRuntime>());
        }

        if (initial.LlamaCpp.Enabled)
        {
            services.TryAddSingleton<LlamaCppProcessHost, ManagedLlamaCppProcessHost>();
            services.TryAddSingleton<LlamaCppRuntime>();
            services.AddSingleton<ILocalRuntime>(static sp => sp.GetRequiredService<LlamaCppRuntime>());
        }

        foreach (var (name, entry) in initial.Attach)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Url))
            {
                continue;
            }
            var runtimeName = name;
            var endpoint = DevicesOptions.ValidateHttpUrl(entry.Url, $"Attach['{runtimeName}'].Url");
            services.AddSingleton<ILocalRuntime>(sp => new OpenAiCompatRuntime(
                runtimeName,
                endpoint,
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("devices.openai-compat"),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ILogger<OpenAiCompatRuntime>>()));
        }
    }

    internal static bool HasLocalLlamaCppModels(IConfiguration configuration, string? configuredModelDirectory)
    {
        var modelDir = !string.IsNullOrWhiteSpace(configuredModelDirectory)
            ? configuredModelDirectory
            : Path.Combine(
                StateHome.Resolve(
                    configuration,
                    new RuntimeOptions { HomeKey = IntoChatOSNames.HomeKey, DefaultHomeDirectoryName = ".intochat" }).Path,
                "models",
                "llama-cpp");
        return Directory.Exists(modelDir)
            && Directory.EnumerateFiles(modelDir, "*.gguf", SearchOption.AllDirectories).Any();
    }
}
