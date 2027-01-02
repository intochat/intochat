using IntoChat.Software.Assistant.Contracts;
using IntoChat.Sdk.Tools.Agents;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Software.Assistant.Internal;
using IntoChat.Software.Assistant.Internal.Activity;
using IntoChat.Software.Assistant.Internal.Agents;
using IntoChat.Software.Assistant.Internal.Approvals;
using IntoChat.Software.Assistant.Internal.Capabilities;
using IntoChat.Software.Assistant.Internal.Media;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Software.Assistant.Internal.Provisioning;
using IntoChat.Software.Assistant.Internal.Tools;
using IntoChat.Software.Assistant.Internal.Work;
using IntoChat.Capabilities;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Compute;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans;

namespace IntoChat.Software.Assistant;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class AssistantSoftware : ISoftware<AssistantOptions, AssistantOptionsValidator>
{
    public const string ManifestName = "assistant";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Assistant",
        Description = "Universal AI Model Fabric, MEAI Turn Pipeline, IOrchestrator, and grain-backed ToolApprovalPolicy.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(AssistantSoftware),
        NeuronTypes =
        [
            typeof(Internal.Assistant),
            typeof(AgentDirectory),
            typeof(AgentAsk),
            typeof(CapabilityIndex),
            typeof(ModelRegistry),
            typeof(ModelProvisioner),
            typeof(ModelTransfer),
            typeof(ModelFabric),
            typeof(ToolApprovalPolicy),
            typeof(Orchestrator),
            typeof(OrchestrationRun),
            typeof(ToolApprovals),
            typeof(Internal.Sessions.AgentThreadSession),
            typeof(AgentTurnCoordinator),
        ],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IAiAsk).Assembly,
        Provides = [new CapabilityId("assistant", 1)],
        ProvidedCapabilities = ["assistant", "ai.turn-engine", "ai.models", "ai.orchestrator"],
    };

    public static void BindOptions(AssistantOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);

        var optionsSection = configuration.GetSection(SoftwareConfiguration.Section(PackageId));
        var globalAiSection = configuration.GetSection("IntoChatOS:AI");
        services.TryAddSingleton<IValidateOptions<AssistantOptions>, AssistantOptionsValidator>();
        services.AddOptions<AssistantOptions>()
            .Configure(opts =>
            {
                if (optionsSection.Exists())
                {
                    BindOptions(opts, optionsSection);
                }

                if (globalAiSection.Exists())
                {
                    if (bool.TryParse(globalAiSection["PreferApacheOnly"], out var preferApache) && preferApache)
                    {
                        opts.PreferApacheOnly = true;
                    }

                    var policySection = globalAiSection.GetSection("EnterprisePolicy");
                    if (policySection.Exists())
                    {
                        policySection.Bind(opts.EnterprisePolicy);
                    }
                }
            });

        services.TryAddSingleton<IComputeQuotaTracker, InMemoryComputeQuotaTracker>();
        services.TryAddTransient<QuotaCapturingDelegatingHandler>();
        services.TryAddTransient<ReasoningSseAdapterHandler>();

        services.AddSoftwareHttpClient<IntoChatInferenceHttpClient>(
            PackageId,
            EgressPolicy.PrivateNetworkAllowed,
            SecretHeaderBinding.Bearer("provider.intochat.api_key"),
            resilience: HttpResilienceProfile.None,
            configure: static c => c.BaseAddress = new Uri("https://generativelanguage.googleapis.com/v1beta/openai/"))
            .AddHttpMessageHandler<QuotaCapturingDelegatingHandler>()
            .AddHttpMessageHandler<ReasoningSseAdapterHandler>();

        services.AddSoftwareHttpClient<HuggingFaceArtifactHttpClient>(
            PackageId,
            EgressPolicy.FixedHosts(
                "huggingface.co",
                "cdn-lfs.huggingface.co",
                "cdn-lfs-us-1.huggingface.co",
                "cdn-lfs-eu-1.huggingface.co",
                "cas-bridge.xethub.hf.co"),
            SecretHeaderBinding.Bearer("provider.huggingface.api_key"),
            resilience: HttpResilienceProfile.None,
            configure: static c => c.Timeout = Timeout.InfiniteTimeSpan);

        services.AddSoftwareHttpClient<OpenRouterHttpClient>(
            PackageId,
            EgressPolicy.FixedHosts("openrouter.ai"),
            SecretHeaderBinding.Bearer("provider.openrouter.api_key"),
            resilience: HttpResilienceProfile.None,
            configure: static c => c.BaseAddress = new Uri("https://openrouter.ai/api/v1/"));

        services.AddSoftwareHttpClient<AnthropicHttpClient>(
            PackageId,
            EgressPolicy.FixedHosts("api.anthropic.com"),
            SecretHeaderBinding.Header("x-api-key", "provider.anthropic.api_key"),
            resilience: HttpResilienceProfile.None,
            configure: static c => c.BaseAddress = new Uri("https://api.anthropic.com/"));

        services.AddSoftwareHttpClient<OpenAiHttpClient>(
            PackageId,
            EgressPolicy.FixedHosts("api.openai.com"),
            SecretHeaderBinding.Bearer("provider.openai.api_key"),
            resilience: HttpResilienceProfile.None,
            configure: static c => c.BaseAddress = new Uri("https://api.openai.com/v1/"));

        services.AddSoftwareHttpClient<OpenAiCompatibleHttpClient>(
            PackageId,
            EgressPolicy.PrivateNetworkAllowed,
            SecretHeaderBinding.Bearer("provider.openai.api_key"),
            resilience: HttpResilienceProfile.None,
            configure: static c => c.BaseAddress = new Uri("https://api.openai.com/v1/"))
            .AddHttpMessageHandler<ReasoningSseAdapterHandler>();

        services.AddSoftwareHttpClient<GoogleGeminiHttpClient>(
            PackageId,
            EgressPolicy.FixedHosts("generativelanguage.googleapis.com"),
            SecretHeaderBinding.Bearer("provider.google.api_key"),
            resilience: HttpResilienceProfile.None,
            configure: static c => c.BaseAddress = new Uri("https://generativelanguage.googleapis.com/v1beta/openai/"));

        services.AddSoftwareHttpClient<CloudProHttpClient>(
            PackageId,
            EgressPolicy.FixedHosts("api.intochat.io"),
            SecretHeaderBinding.Slot("provider.host.api_key"),
            resilience: HttpResilienceProfile.None,
            configure: static c => c.BaseAddress = new Uri("https://api.intochat.io/compute/v1/"))
            .AddHttpMessageHandler<QuotaCapturingDelegatingHandler>();

        services.AddHttpClient<OllamaHttpClient>(static c => c.Timeout = Timeout.InfiniteTimeSpan);
        services.AddHttpClient<LocalLlamaCppHttpClient>(static c => c.Timeout = Timeout.InfiniteTimeSpan);
        services.AddHttpClient<ArtifactDownloadHttpClient>(static c => c.Timeout = Timeout.InfiniteTimeSpan);
        services.TryAddSingleton<HardwareProbeService>();
        services.TryAddSingleton<ResumableCasDownloader>();
        services.TryAddSingleton<RuntimeBinaryProvisioner>();
        services.TryAddSingleton<ModelTransferQueue>();
        services.TryAddSingleton<LocalMemoryGovernor>();
        services.AddHostedService(static sp => sp.GetRequiredService<LocalMemoryGovernor>());
        services.AddHostedService<ModelTransferWorker>();
        services.TryAddSingleton<TurnConcurrencyGate>();
        services.TryAddSingleton<ActivityEventBroker>();
        services.TryAddSingleton<OrchestrationExecutionQueue>();
        services.AddHostedService<OrchestrationExecutionWorker>();
        services.TryAddSingleton<LocalLlamaCppRuntime>();
        services.TryAddSingleton<ILocalInferenceDiscovery, LocalInferenceDiscovery>();
        services.TryAddSingleton<IntoChatClusterDiscovery>();
        services.TryAddSingleton<AntigravityCliDiscovery>();
        services.TryAddSingleton<OpenAiModelDiscovery>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IntoChat.Sdk.Settings.ISettingsContributor, AssistantSettingsContributor>());
        _ = services.AddModuleEndpoints(ProvisionerEndpoints.Map);
        _ = services.AddModuleEndpoints(BrainActivityEndpoints.Map);
        _ = services.AddModuleEndpoints(GeneratedMediaEndpoints.Map);

        services.TryAddSingleton<IProviderChatClientFactory, SmartRoutingChatClientFactory>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeClientFactory, LlamaCppRuntimeClientFactory>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeClientFactory, OllamaRuntimeClientFactory>());
        services.TryAddSingleton<AiModelRouter>();
        services.TryAddSingleton<IAgentTurnDispatcher, OrleansAgentTurnDispatcher>();
        services.TryAddSingleton<CompositeEmbeddingGenerator>();
        services.TryAddSingleton<TurnPipeline>();
        services.TryAddKeyedSingleton<Microsoft.Extensions.AI.IChatClient>(
            StreamingAssistantChatClient.ServiceKey,
            static (sp, _) => new StreamingAssistantChatClient(
                sp.GetRequiredService<TurnPipeline>(),
                sp.GetRequiredService<INeuronProxies>(),
                sp.GetService<ICallerAmbient>()));
        services.TryAddSingleton<IToolExecutionGate>(sp => new ToolExecutionGate(
            (brainId, convKey) => sp.GetRequiredService<IGrainFactory>().GetGrain<IToolApprovalPolicy>($"{brainId}/{IToolApprovalPolicy.Key(convKey)}"),
            sp.GetService<IFastCdcInformationStore>(),
            sp.GetService<IOptions<AssistantOptions>>()));
    }
}
