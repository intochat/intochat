using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Components;
using DigitalBrain.Graph;
using DigitalBrain.Hosting;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Invocation;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.State;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Pricing;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.SystemOne;
using IntoChat.OS.Modules.AI.Workflows;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI;

[DigitalBrain.Modules.Module(ModuleName)]
public sealed class AIModule : DigitalBrain.Modules.Module, IHttpModule
{
    public static Assembly? Contracts { get; } = typeof(IAgentContext).Assembly;
    public static IntegrationSchema[] Integrations => AiIntegrations.All;
    public static IntegrationSchema OpenAIIntegration => AiIntegrations.OpenAI;
    public static IntegrationSchema OpenRouterIntegration => AiIntegrations.OpenRouter;
    public static IntegrationSchema AzureFoundryIntegration => AiIntegrations.AzureFoundry;
    public static IntegrationSchema TypeSafeIntegration => AiIntegrations.TypeSafe;
    public static ConnectorDefinition[] Connectors => ModelConnectors.All;

    internal const string ModuleName = "ai";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<AIOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId(ModuleName)))],
        Secrets: []);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddLogging();
        var options = AIOptionsRuntime.Read(configuration);
        RegisterProtocols(services);
        RegisterStorageAndMemory(services, configuration);
        RegisterModelAndCredentialServices(services, configuration, options);
        RegisterAgentAndResonanceServices(services);
    }

    public void Configure(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        AiGiEndpoints.MapEndpoints(endpoints);
        foreach (var extension in endpoints.ServiceProvider.GetServices<IAiMediaExtension>())
        {
            extension.MapEndpoints(endpoints);
        }
    }

    internal static Caller? StampedCaller(HttpContext http) => AiGiEndpoints.StampedCaller(http);

    internal static string CatalogKey(Caller? caller) => AiGiEndpoints.CatalogKey(caller);

    private static void RegisterProtocols(IServiceCollection services)
    {
        RuntimeProtocol.Register(ConversationJsonContext.Default);
        RuntimeProtocol.Register(WorkJsonContext.Default);
        RuntimeProtocol.Register(Orchestration.MissionOrchestrationJsonContext.Default);
        RuntimeProtocol.Register(AiInferenceJson.Default);
        RuntimeProtocol.Register(AiModuleWebJsonContext.Default);
        RuntimeProtocol.Register(AttachmentJsonContext.Default);
        RuntimeProtocol.Register(DevicesHttpJson.Default);
        BrainStorageHosting.AddJournalFormatResolver(services, WorkJsonContext.Default);
        BrainStorageHosting.AddJournalFormatResolver(services, Orchestration.MissionOrchestrationJsonContext.Default);
    }

    private static void RegisterStorageAndMemory(IServiceCollection services, IConfiguration configuration)
    {
        var homeRoot = configuration[IntoChatOSNames.HomeKey];
        var vectorRoot = SovereignHome.IsAmnesicToken(homeRoot)
            ? null
            : Path.Combine(homeRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat"), "vectors");
        var sovereignHome = SovereignHome.Resolve(configuration);
        services.TryAddSingleton(sovereignHome);
        services.TryAddSingleton(static _ => new ProcrustesCompassAligner());
        services.TryAddSingleton<IBrainVectorStore>(static sp => new InMemoryBrainVectorStore(sp.GetRequiredService<ProcrustesCompassAligner>()));
        services.TryAddSingleton<IMemoryEmbedder>(sp => new HybridMemoryEmbedder(
            sp.GetServices<ILocalRuntime>(), sp, sp.GetRequiredService<ILogger<HybridMemoryEmbedder>>()));
        services.TryAddSingleton<LocalHybridVectorMemoryIndex>(sp => new LocalHybridVectorMemoryIndex(
            vectorRoot,
            sp.GetRequiredService<IMemoryEmbedder>(),
            sp.GetService<IBrainVectorStore>(),
            sp.GetRequiredService<ProcrustesCompassAligner>(),
            sp.GetService<IMasterKeyCustody>(),
            sp.GetRequiredService<ILogger<LocalHybridVectorMemoryIndex>>()));
        services.TryAddSingleton<IVectorMemoryIndex>(sp => new QdrantHybridVectorMemoryIndex(
            sp.GetRequiredService<LocalHybridVectorMemoryIndex>(),
            sp.GetRequiredService<IMemoryEmbedder>(),
            sp.GetService<IQdrant>(),
            sp.GetService<IConfiguration>() ?? configuration,
            sp.GetRequiredService<ILogger<QdrantHybridVectorMemoryIndex>>()));
    }

    private static void RegisterModelAndCredentialServices(IServiceCollection services, IConfiguration configuration, AIOptions options)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ICredentialResolver, LayeredCredentialResolver>();
        services.TryAddSingleton<IAiCredentials>(sp =>
            sp.GetService<IModuleIntegrations<AIModule>>() is { } integrations
                ? new RegistrationCredentials(integrations, sp.GetRequiredService<TimeProvider>(), sp.GetService<IBrainProviderKeys>(), sp.GetService<EdgeAuthority>(), sp.GetService<ICredentialResolver>())
                : new FixedAiCredentials());
        services.TryAddSingleton<BrainKeyAvailability>();
        services.TryAddSingleton<ProviderPublicEndpoints>();
        services.TryAddSingleton<ModelsDevRegistry>();
        services.AddHostedService<ModelsDevSyncService>();
        services.TryAddSingleton<IPriceList, ModelPriceList>();
        AIClients.Add(services);
        services.AddHttpClient();
        services.AddOsEgressHost(configuration);
        services.AddEgressClient(HttpSystemOne.HttpClientName, EgressPolicy.LoopbackAllowed);
        services.AddEgressClient(InferenceConnectionNeuron.HttpClientName, EgressPolicy.LoopbackAllowed);
        services.TryAddSingleton<InferenceConnectionClients>();
        services.TryAddSingleton<HttpSystemOne>();
        services.TryAddSingleton<ModelCatalog>();
        services.TryAddSingleton<LocalModelReadinessProbe>(static sp => new LocalModelReadinessProbe(sp));
        services.TryAddSingleton<EntityPerceptionService>();
        services.TryAddSingleton<IModelRoleClients, ModelRoleClients>();
        services.TryAddSingleton<IOfferedWorkflows, OfferedWorkflows>();
        services.TryAddSingleton<NeuronSurface>();
        services.AddSingleton<ICapabilitySource, AiModelCapabilities>();
        AIClients.AddImageGeneration(services, options, configuration[IntoChatOSNames.TopologyKey]);
        services.TryAddSingleton<FileAttachmentStore>();
        services.TryAddSingleton<SharedAttachmentRelay>();
    }

    private static void RegisterAgentAndResonanceServices(IServiceCollection services)
    {
        services.TryAddSingleton<IAiVoiceTurnPolicy, DefaultAiVoiceTurnPolicy>();
        services.TryAddSingleton<IConversationMigrationService, ConversationMigrationService>();
        services.TryAddSingleton<IConversationTurnRouter, DirectConversationTurnRouter>();
        services.TryAddSingleton<SandboxedRuleExpressionEvaluator>();
        services.TryAddSingleton<IRuleExpressionEvaluator>(static sp => sp.GetRequiredService<SandboxedRuleExpressionEvaluator>());
        services.TryAddSingleton<BrainResonanceCoordinator>(static sp => new BrainResonanceCoordinator(
            sp.GetService<IBrainVectorStore>(),
            sp.GetService<IBrainGraphStore>(),
            sp.GetService<TimeProvider>(),
            sp.GetService<IGraphBCsrStore>(),
            sp.GetService<IBrainCasStore>(),
            sp.GetService<SandboxedRuleExpressionEvaluator>(),
            sp.GetService<ProcrustesCompassAligner>())
        {
            HostResolver = brain =>
            {
                if (sp.GetService<global::Orleans.IGrainFactory>() is null || sp.GetService<EdgeAuthority>() is not { } authority)
                {
                    return null;
                }

                var resolvedBrain = string.IsNullOrWhiteSpace(brain.Value) ? new BrainId("owner") : brain;
                var mind = NeuronProxyHosting.CallAs<IBrainMind>(sp, new NeuronId(resolvedBrain, BrainMindNeuron.NeuronType, BrainMindNeuron.DefaultKey), authority.Module(ModuleName, resolvedBrain));
                return new BrainMindHost(mind, resolvedBrain, authority);
            },
        });
    }
}
