using System.Reflection;
using IntoChat.Access;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Http;
using IntoChat.Chat;
using IntoChat.Host.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.Strategies;
using IntoChat.Hosting;
using IntoChat.Invocation;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Agents.Context;
using IntoChat.Modules.AI.Attachments;
using IntoChat.Modules.AI.Connections;
using IntoChat.Modules.AI.Media;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.AI.Resonance.Application;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Options;
using IntoChat.Software;
using IntoChat.State;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.AI;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class InoSoftware : ISoftware<AiRuntimeOptions>
{
    public const string ManifestName = "ino";
    public const string ModuleName = "ai";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static string OptionsSection => AiRuntimeOptions.Section;

    public static Assembly? Contracts { get; } = typeof(IAgentContext).Assembly;
    public static IntegrationSchema[] Integrations => AiIntegrations.All;
    public static IntegrationSchema OpenAIIntegration => AiIntegrations.OpenAI;
    public static IntegrationSchema OpenRouterIntegration => AiIntegrations.OpenRouter;
    public static IntegrationSchema AzureFoundryIntegration => AiIntegrations.AzureFoundry;
    public static IntegrationSchema TypeSafeIntegration => AiIntegrations.TypeSafe;
    public static ConnectorDefinition[] Connectors => ModelConnectors.All;

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Ino Assistant",
        Description = "Built-in IntoChat assistant persona, turn engine, model routing, and cognitive synapses.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(InoSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IAgentContext).Assembly,
        Provides = [new CapabilityId("assistant", 1)],
        Requires =
        [
            new SoftwareId("intochat", "chat"),
            new SoftwareId("intochat", "memory"),
        ],
        Integrations = AiIntegrations.All,
        Connectors = ModelConnectors.All,
        SubModuleIds =
        [
            ModuleName,
            DevicesHosting.ManifestName,
        ],
        Settings =
        [
            Setting.Of<AiRuntimeOptions>(OptionsSection),
            Setting.Of<DevicesOptions>(ModuleConfiguration.ModuleOptionsSection(DevicesHosting.ManifestName)),
        ],
        Hosting = new SoftwareHosting(
            ResourceName: ManifestName,
            OptionsSection: OptionsSection),
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddLogging();
        _ = services.AddOptions<AiRuntimeOptions>().BindConfiguration(OptionsSection);
        services.AddSingleton<IValidateOptions<AiRuntimeOptions>, AiRuntimeOptionsValidator>();
        RegisterProtocols();
        RegisterStorageAndMemory(services, configuration);
        RegisterModelAndCredentialServices(services, configuration);
        RegisterResonanceServices(services);
        if (ModuleConfiguration.IsEnabled(configuration, DevicesHosting.ManifestName))
        {
            DevicesHosting.ConfigureServices(services, configuration);
        }

        _ = services.AddModuleEndpoints(endpoints =>
        {
            AiEndpoints.MapEndpoints(endpoints);
            if (ModuleConfiguration.IsEnabled(configuration, DevicesHosting.ManifestName))
            {
                DevicesHosting.MapEndpoints(endpoints);
            }
        });
    }

    internal static Caller? StampedCaller(HttpContext http) => http.GetStampedCaller();

    internal static string CatalogKey(Caller? caller) => AiEndpoints.CatalogKey(caller);

    internal static void RegisterAiClientDefaults(IServiceCollection services)
    {
        services.AddLogging();
        RegisterEmbeddings(services);
        services.TryAddSingleton<ModelCatalog>();
        services.TryAddSingleton<IChatClient>(static sp => new LazyDefaultChatClient(sp));
        services.TryAddSingleton(DefaultEmbeddingGenerator);
    }

    private static void RegisterProtocols()
    {
        RuntimeProtocol.Register(ChatJsonContext.Default);
        RuntimeProtocol.Register(ConversationJsonContext.Default);
        RuntimeProtocol.Register(AiInferenceJson.Default);
        RuntimeProtocol.Register(AiModuleWebJsonContext.Default);
        RuntimeProtocol.Register(AttachmentJsonContext.Default);
        RuntimeProtocol.Register(DevicesHttpJson.Default);
    }

    private static void RegisterStorageAndMemory(IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(SovereignHome.Resolve(configuration));
        services.TryAddSingleton<IBrainVectorStore>(static _ => new InMemoryBrainVectorStore());
        services.TryAddSingleton<IMemoryEmbedder>(sp => new HybridMemoryEmbedder(
            sp.GetServices<ILocalRuntime>(), sp, sp.GetRequiredService<ILogger<HybridMemoryEmbedder>>()));
        services.TryAddSingleton<IntoChat.Memory.IMemoryStore, IntoChat.Persistence.Memory.InMemoryMemoryStore>();
    }

    private static void RegisterModelAndCredentialServices(IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ICredentialResolver, LayeredCredentialResolver>();
        services.TryAddSingleton<ModelsDevRegistry>();
        services.AddHostedService<ModelsDevSyncService>();
        RegisterAiClientDefaults(services);
        services.AddHttpClient();
        services.AddOsEgressHost(configuration);
        services.AddEgressClient(HttpSystemOne.HttpClientName, EgressPolicy.LoopbackAllowed);
        services.AddEgressClient(InferenceConnectionNeuron.HttpClientName, EgressPolicy.LoopbackAllowed);
        services.TryAddSingleton<OpenAiEndpointClientFactory>();
        services.TryAddSingleton<InferenceConnectionClients>();
        services.TryAddSingleton<HttpSystemOne>();
        services.TryAddSingleton<ModelCatalog>();
        services.TryAddSingleton<LocalModelReadinessProbe>(static sp => new LocalModelReadinessProbe(sp));
        services.TryAddSingleton<IModelRoleClients, ModelRoleClients>();
        services.TryAddSingleton<NeuronSurface>();
        RegisterImageGeneration(services);
        services.TryAddSingleton<FileAttachmentStore>();
        services.TryAddSingleton<SharedAttachmentRelay>();
    }

    private static void RegisterResonanceServices(IServiceCollection services)
    {
        services.TryAddSingleton<IAiVoiceTurnPolicy, DefaultAiVoiceTurnPolicy>();
        services.TryAddSingleton<IConversationTurnRunner, InoConversationTurnRunner>();
        services.TryAddSingleton<SandboxedRuleExpressionEvaluator>();
        services.TryAddSingleton<IRuleExpressionEvaluator>(static sp => sp.GetRequiredService<SandboxedRuleExpressionEvaluator>());
        services.TryAddSingleton<BrainResonanceCoordinator>(static sp => new BrainResonanceCoordinator(
            sp.GetService<IBrainVectorStore>(),
            sp.GetService<IBrainGraphStore>(),
            sp.GetService<TimeProvider>(),
            sp.GetService<IGraphBCsrStore>(),
            sp.GetService<IBrainCasStore>(),
            sp.GetService<SandboxedRuleExpressionEvaluator>())
        {
            HostResolver = brain => ResolveBrainMindHost(sp, brain),
        });
    }

    private static BrainMindHost? ResolveBrainMindHost(IServiceProvider sp, BrainId brain)
    {
        if (sp.GetService<global::Orleans.IGrainFactory>() is null || sp.GetService<CallerAuthority>() is not { } authority)
        {
            return null;
        }

        var resolvedBrain = string.IsNullOrWhiteSpace(brain.Value) ? new BrainId("owner") : brain;
        var proxies = sp.GetService<INeuronProxies>();
        if (proxies is null) { return null; }
        var mind = proxies.Get<IBrainMind>(new NeuronId(resolvedBrain, BrainMindNeuron.NeuronType, BrainMindNeuron.DefaultKey));
        return new BrainMindHost(mind, resolvedBrain, authority);
    }

    private static void RegisterImageGeneration(IServiceCollection services)
    {
        var card = KnownModels.Find(KnownModels.Defaults.Cloud[ModelRole.Image].Value);
        if (card is null || !card.Can.HasFlag(Abilities.Image))
        {
            services.AddSingleton<IImageGeneration>(_ => throw new InvalidOperationException("No default image model is available."));
            return;
        }

        services.AddSingleton<IImageGeneration>(sp => new OpenAIImageGeneration(
            card,
            sp.GetRequiredService<ICredentialResolver>(),
            sp.GetService<EgressHost>() ?? EgressHost.Hosted));
    }

    private static void RegisterEmbeddings(IServiceCollection services)
    {
        foreach (var card in KnownModels.All.Where(static c => c.Can.HasFlag(Abilities.Embed)))
        {
            if (ProviderFactoryRegistry.Supports(card.Provider))
            {
                services.AddKeyedSingleton<IEmbeddingGenerator<string, Embedding<float>>>(card.Id, (provider, _) =>
                    new ResolvingEmbeddingGenerator(ct => ProviderFactoryRegistry.CreateEmbeddingGenerator(
                        card,
                        provider.GetService<EgressHost>() ?? EgressHost.Hosted,
                        provider.GetRequiredService<ICredentialResolver>(),
                        ct)));
            }
            else if (card.Where == Where.Device)
            {
                services.AddKeyedSingleton<IEmbeddingGenerator<string, Embedding<float>>>(card.Id, (provider, _) =>
                {
                    var runtime = provider.GetServices<ILocalRuntime>().FirstOrDefault(r => r.Id == RuntimeId.Ollama)
                        ?? throw new InvalidOperationException($"No local embedding runtime is registered for '{card.Id.Value}'.");
                    return runtime.Embed(card.Id)
                        ?? throw new InvalidOperationException($"Runtime '{runtime.Id.Value}' does not support embeddings for '{card.Id.Value}'.");
                });
            }
        }
    }

    private static async Task<IChatClient> DefaultChatClientAsync(IServiceProvider provider, CancellationToken cancellationToken)
    {
        var catalog = provider.GetRequiredService<ModelCatalog>();
        var resolved = await catalog.Decide(brainId: null, ModelRole.Chat, ct: cancellationToken).ConfigureAwait(false);
        return resolved.Provider is AiProvider.Host
            ? throw new NoProviderConfiguredException("No chat provider is configured. Provision a provider integration or configure an Ollama endpoint.")
            : await catalog.CreateClient(resolved, cancellationToken, invokesTools: true).ConfigureAwait(false);
    }

    private static IEmbeddingGenerator<string, Embedding<float>> DefaultEmbeddingGenerator(IServiceProvider provider)
    {
        var options = provider.GetService<IOptions<AiRuntimeOptions>>()?.Value;
        var local = KnownModels.EmbeddingGemma;
        if (provider.GetServices<ILocalRuntime>().Any(static r => r.Id == RuntimeId.Ollama) || options?.OllamaEndpoint is not null)
        {
            return provider.GetRequiredKeyedService<IEmbeddingGenerator<string, Embedding<float>>>(local.Id);
        }

        if (KnownModels.Defaults.Cloud.TryGetValue(ModelRole.Embed, out var cloudDefaultId)
            && KnownModels.Find(cloudDefaultId.Value) is { } cloudDefault)
        {
            return provider.GetRequiredKeyedService<IEmbeddingGenerator<string, Embedding<float>>>(cloudDefault.Id);
        }

        throw new InvalidOperationException($"No embedding model is configured. Enable a local Ollama runtime for {local.Id}, or configure a cloud embedding provider.");
    }

    private sealed class LazyDefaultChatClient(IServiceProvider provider) : IChatClient
    {
        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => await (await DefaultChatClientAsync(provider, cancellationToken).ConfigureAwait(false)).GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var client = await DefaultChatClientAsync(provider, cancellationToken).ConfigureAwait(false);
            await foreach (var update in client.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false)) { yield return update; }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
        public void Dispose() { }
    }

    private sealed class ResolvingEmbeddingGenerator(Func<CancellationToken, Task<IEmbeddingGenerator<string, Embedding<float>>>> create)
        : IEmbeddingGenerator<string, Embedding<float>>
    {
        public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
            => await (await create(cancellationToken).ConfigureAwait(false)).GenerateAsync(values, options, cancellationToken).ConfigureAwait(false);

        public object? GetService(Type serviceType, object? serviceKey = null) => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
        public void Dispose() { }
    }
}
