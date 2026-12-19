using DigitalBrain.Capabilities.Compute;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.AI.Media;
using IntoChat.OS.Modules.AI.Metering;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI;

internal static class AIClients
{
    internal static readonly string ConfigurationRoot = AIKeys.Options;
    private const string TelemetrySource = "IntoChat.OS.Modules.AI";

    internal static void Add(IServiceCollection services)
    {
        services.AddLogging();
        services.TryAddSingleton<ProviderExecutionLimiter>();

        RegisterEmbeddings(services);

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<AIOptions>, TopologyAiOptionsPostConfigure>());
        services.TryAddSingleton<ModelCatalog>();
        services.TryAddSingleton(provider =>
        {
            var ai = provider.GetRequiredService<IOptions<AIOptions>>().Value;
            var topology = provider.GetService<IConfiguration>()?[IntoChatOSNames.TopologyKey];
            return new AIDefaults(RoleMaps.Explicit(ai, topology, ModelRole.Chat)?.Value ?? string.Empty);
        });
        services.TryAddSingleton(DefaultChatClient);
        services.TryAddSingleton(DefaultEmbeddingGenerator);
        services.AddHostedService<LlmWarmupHostedService>();
    }

    private static void RegisterEmbeddings(IServiceCollection services)
    {
        foreach (var card in KnownModels.All.Where(static c => c.Can.HasFlag(Abilities.Embed)))
        {
            if (ProviderFactoryRegistry.Supports(card.Provider))
            {
                services.AddKeyedSingleton(card.Id, (provider, _) => BuildCloudEmbedder(provider, card));
            }
            else if (card.Where == Where.Device)
            {
                services.AddKeyedSingleton(card.Id, (provider, _) => BuildDeviceEmbedder(provider, card));
            }
        }
    }

    private static IEmbeddingGenerator<string, Embedding<float>> BuildCloudEmbedder(IServiceProvider provider, ModelCard card)
    {
        var inner = new RebuildingEmbeddingGenerator(
            ct => ProviderFactoryRegistry.CreateEmbeddingGenerator(
                card,
                provider.GetRequiredService<IOptions<AIOptions>>().Value,
                provider.GetRequiredService<IAiCredentials>(),
                ct),
            GenerationOf(provider, card.Provider));
        IEmbeddingGenerator<string, Embedding<float>> limited = new LimitedEmbeddingGenerator(inner, provider.GetRequiredService<ProviderExecutionLimiter>());
        return provider.GetService<ICostMeter>() is { } meter
            ? new MeteringEmbeddingGenerator(limited, meter, FundingOf(card.Provider), card.Id.Value, provider.GetRequiredService<ILogger<MeteringEmbeddingGenerator>>())
            : limited;
    }

    private static IEmbeddingGenerator<string, Embedding<float>> BuildDeviceEmbedder(IServiceProvider provider, ModelCard card)
    {
        var runtime = provider.GetServices<ILocalRuntime>().FirstOrDefault(r => r.Id == RuntimeId.Ollama)
            ?? throw new InvalidOperationException($"No local embedding runtime is registered for '{card.Id.Value}'.");
        var inner = runtime.Embed(card.Id)
            ?? throw new InvalidOperationException($"Runtime '{runtime.Id.Value}' does not support embeddings for '{card.Id.Value}'.");
        IEmbeddingGenerator<string, Embedding<float>> limited = new LimitedEmbeddingGenerator(inner, provider.GetRequiredService<ProviderExecutionLimiter>());
        return provider.GetService<ICostMeter>() is { } meter
            ? new MeteringEmbeddingGenerator(limited, meter, Funding.Local, card.Id.Value, provider.GetRequiredService<ILogger<MeteringEmbeddingGenerator>>())
            : limited;
    }

    private sealed class TopologyAiOptionsPostConfigure(IServiceProvider services) : IPostConfigureOptions<AIOptions>
    {
        public void PostConfigure(string? name, AIOptions options)
        {
            var configuration = services.GetService<IConfiguration>();
            ModelCatalog.ApplyTopologyDefaults(options, configuration);
            if (configuration is not null)
            {
                options.EgressHost = EgressHosting.HostOf(configuration);
            }
        }
    }

    private static Funding FundingOf(AiProvider provider)
        => AiIntegrations.KeyedProviders.Contains(provider) ? Funding.Integration : Funding.Local;

    private static Funding FundingOf(string provider)
        => Enum.TryParse<AiProvider>(provider, out var parsed) ? FundingOf(parsed) : Funding.Local;

    private static Func<CancellationToken, Task<long>> GenerationOf(IServiceProvider services, AiProvider provider)
        => ct => AiIntegrations.KeyedProviders.Contains(provider)
            ? services.GetRequiredService<IAiCredentials>().GenerationOf(AiIntegrations.IdOf(provider), ct)
            : Task.FromResult(0L);

    internal static IChatClient BuildChatPipeline(IServiceProvider provider, ModelCard card, IChatClient innerClient)
        => BuildChatPipeline(provider, card.Can.HasFlag(Abilities.Tools), card.Id.Value, innerClient, card.Provider.ToString(), card.Id.Value);

    internal static IChatClient BuildChatPipeline(
        IServiceProvider provider, bool supportsTools, string telemetryName, IChatClient innerClient, string? meterProvider = null,
        string? meterModel = null, bool rejectUnsupportedTools = false, bool useFunctionInvocation = true, ILoggerFactory? loggerFactory = null)
    {
        var configuration = provider.GetRequiredService<IOptions<AIOptions>>().Value;
        var resolvedLoggerFactory = loggerFactory ?? provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;
        var pipeline = new ChatClientBuilder(innerClient);
        if (!supportsTools) { pipeline = StripUnsupportedTools(pipeline, rejectUnsupportedTools); }
        if (useFunctionInvocation) { pipeline = pipeline.UseFunctionInvocation(); }
        pipeline = pipeline.UseOpenTelemetry(loggerFactory: resolvedLoggerFactory, sourceName: $"{TelemetrySource}.{telemetryName}", configure: t => t.EnableSensitiveData = configuration.Telemetry.EnableSensitiveData ?? false);
        if (meterProvider is not null && meterModel is not null && provider.GetService<ICostMeter>() is { } meter)
        {
            pipeline = pipeline.Use(inner => new MeteringChatClient(inner, meter, FundingOf(meterProvider), meterModel, resolvedLoggerFactory.CreateLogger<MeteringChatClient>()));
        }
        if (provider.GetService<ProviderExecutionLimiter>() is { } limiter) { pipeline = pipeline.Use(inner => new LimitedChatClient(inner, limiter)); }
        return pipeline.Build(provider);
    }

    private static ChatClientBuilder StripUnsupportedTools(ChatClientBuilder pipeline, bool rejectUnsupportedTools)
        => pipeline.Use(async (messages, options, next, cancellationToken) =>
        {
            if (options?.Tools is { Count: > 0 })
            {
                if (rejectUnsupportedTools) { throw new InvalidOperationException("The pinned model does not declare tool support."); }
                options = options.Clone();
                options.Tools = null;
                options.ToolMode = null;
            }
            await next(messages, options, cancellationToken).ConfigureAwait(false);
        });

    private static IChatClient DefaultChatClient(IServiceProvider provider)
        => new RebuildingChatClient(ct => DefaultChatClientAsync(provider, ct), _ => Task.FromResult(0L));

    private static async Task<IChatClient> DefaultChatClientAsync(IServiceProvider provider, CancellationToken cancellationToken)
    {
        var catalog = provider.GetRequiredService<ModelCatalog>();
        var resolved = await catalog.Decide(brainId: null, ModelRole.Chat, ct: cancellationToken).ConfigureAwait(false);
        if (resolved.Provider is AiProvider.Host)
        {
            throw new NoProviderConfiguredException("No chat provider is configured. Provision a provider integration or configure an Ollama endpoint.");
        }
        return await catalog.CreateClient(resolved, cancellationToken, invokesTools: true).ConfigureAwait(false);
    }

    private static IEmbeddingGenerator<string, Embedding<float>> DefaultEmbeddingGenerator(IServiceProvider provider)
    {
        var configuration = provider.GetRequiredService<IOptions<AIOptions>>().Value;
        var topology = provider.GetService<IConfiguration>()?[IntoChatOSNames.TopologyKey];
        if (RoleMaps.Explicit(configuration, topology, ModelRole.Embed) is { Value.Length: > 0 } id)
        {
            var configured = KnownModels.Find(id.Value);
            if (configured is null || !configured.Can.HasFlag(Abilities.Embed))
            { throw UnknownModel(AIKeys.Roles, id.Value, KnownModels.All.Where(static c => c.Can.HasFlag(Abilities.Embed)).Select(static c => c.Id.Value)); }
            return provider.GetRequiredKeyedService<IEmbeddingGenerator<string, Embedding<float>>>(configured.Id);
        }

        if (string.Equals(IntoChatOSNames.CanonicalTopology(topology), IntoChatOSNames.TopologyCloud, StringComparison.Ordinal))
        {
            if (!string.IsNullOrWhiteSpace(configuration.AzureFoundry.Endpoint)) { return provider.GetRequiredKeyedService<IEmbeddingGenerator<string, Embedding<float>>>(KnownModels.FoundryTextEmbedding3Small.Id); }
            if (KnownModels.Defaults.Cloud.TryGetValue(ModelRole.Embed, out var cloudDefaultId) && KnownModels.Find(cloudDefaultId.Value) is { } cloudDefault)
            { return provider.GetRequiredKeyedService<IEmbeddingGenerator<string, Embedding<float>>>(cloudDefault.Id); }
        }

        var local = KnownModels.EmbeddingGemma;
        var hasLocalRuntime = provider.GetServices<ILocalRuntime>().Any(static r => r.Id == RuntimeId.Ollama);
        if (!hasLocalRuntime && string.IsNullOrEmpty(configuration.Ollama.Endpoint))
        {
            throw new InvalidOperationException($"No embedding model is configured. Enable a local Ollama runtime for {local.Id}, or pin {AIKeys.Role(Where.Cloud, ModelRole.Embed)} to a configured cloud embedding ({string.Join(", ", KnownModels.All.Where(static c => c.Can.HasFlag(Abilities.Embed)).Select(static c => c.Id.Value))}).");
        }
        return provider.GetRequiredKeyedService<IEmbeddingGenerator<string, Embedding<float>>>(local.Id);
    }

    internal static void AddImageGeneration(IServiceCollection services, AIOptions configuration, string? topology = null)
    {
        var configuredId = RoleMaps.Explicit(configuration, topology, ModelRole.Image);
        var card = configuredId is { Value.Length: > 0 } id
            ? KnownModels.Find(id.Value)
            : KnownModels.Find(KnownModels.Defaults.Cloud[ModelRole.Image].Value);
        if (card is null || !card.Can.HasFlag(Abilities.Image))
        {
            services.AddSingleton<IImageGeneration>(_ => throw UnknownModel(
                AIKeys.Roles, configuredId?.Value ?? string.Empty,
                KnownModels.All.Where(static c => c.Can.HasFlag(Abilities.Image)).Select(static c => c.Id.Value)));
            return;
        }
        services.AddSingleton<IImageGeneration>(sp => new OpenAIImageGeneration(
            card, sp.GetRequiredService<IAiCredentials>(), sp.GetService<IOptions<AIOptions>>()?.Value ?? configuration));
    }

    private static InvalidOperationException UnknownModel(string configurationKey, string modelId, IEnumerable<string> knownIds)
        => new($"{configurationKey} names unknown model '{modelId}'. Known models: {string.Join(", ", knownIds)}.");
}
