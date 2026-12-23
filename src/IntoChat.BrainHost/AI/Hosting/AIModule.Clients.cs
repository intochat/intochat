using IntoChat.Capabilities.Compute;
using IntoChat.Capabilities.Http;
using IntoChat.Host.Configuration;
using IntoChat.Modules.AI.Media;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Devices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.AI;

internal sealed partial class AIModule
{
    internal static void RegisterAiClientDefaults(IServiceCollection services)
    {
        services.AddLogging();
        RegisterEmbeddings(services);
        services.TryAddSingleton<ModelCatalog>();
        services.TryAddSingleton(static _ => new AIDefaults(string.Empty));
        services.TryAddSingleton(DefaultChatClient);
        services.TryAddSingleton(DefaultEmbeddingGenerator);
    }

    internal static void RegisterImageGeneration(IServiceCollection services, string? topology = null)
    {
        var card = KnownModels.Find(KnownModels.Defaults.Cloud[ModelRole.Image].Value);
        if (card is null || !card.Can.HasFlag(Abilities.Image))
        {
            services.AddSingleton<IImageGeneration>(_ => throw new InvalidOperationException("No default image model is available."));
            return;
        }

        services.AddSingleton<IImageGeneration>(sp => new OpenAIImageGeneration(
            card,
            sp.GetRequiredService<IAiCredentials>(),
            sp.GetService<EgressHost>() ?? EgressHost.Hosted));
    }

    private static void RegisterEmbeddings(IServiceCollection services)
    {
        foreach (var card in KnownModels.All.Where(static c => c.Can.HasFlag(Abilities.Embed)))
        {
            if (ProviderFactoryRegistry.Supports(card.Provider))
            {
                services.AddKeyedSingleton(card.Id, (provider, _) => new RebuildingEmbeddingGenerator(
                    ct => ProviderFactoryRegistry.CreateEmbeddingGenerator(
                        card,
                        provider.GetService<EgressHost>() ?? EgressHost.Hosted,
                        provider.GetRequiredService<IAiCredentials>(),
                        ct),
                    GenerationOf(provider, card.Provider)));
            }
            else if (card.Where == Where.Device)
            {
                services.AddKeyedSingleton(card.Id, (provider, _) => BuildDeviceEmbedder(provider, card));
            }
        }
    }

    private static IEmbeddingGenerator<string, Embedding<float>> BuildDeviceEmbedder(IServiceProvider provider, ModelCard card)
    {
        var runtime = provider.GetServices<ILocalRuntime>().FirstOrDefault(r => r.Id == RuntimeId.Ollama)
            ?? throw new InvalidOperationException($"No local embedding runtime is registered for '{card.Id.Value}'.");
        return runtime.Embed(card.Id)
            ?? throw new InvalidOperationException($"Runtime '{runtime.Id.Value}' does not support embeddings for '{card.Id.Value}'.");
    }

    private static Func<CancellationToken, Task<long>> GenerationOf(IServiceProvider services, AiProvider provider)
        => ct => AiIntegrations.KeyedProviders.Contains(provider)
            ? services.GetRequiredService<IAiCredentials>().GenerationOf(AiIntegrations.IdOf(provider), ct)
            : Task.FromResult(0L);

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
        var options = provider.GetService<IOptions<AiRuntimeOptions>>()?.Value;
        var topology = provider.GetService<IConfiguration>()?[IntoChatOSNames.TopologyKey];
        if (string.Equals(IntoChatOSNames.CanonicalTopology(topology), IntoChatOSNames.TopologyCloud, StringComparison.Ordinal)
            && KnownModels.Defaults.Cloud.TryGetValue(ModelRole.Embed, out var cloudDefaultId)
            && KnownModels.Find(cloudDefaultId.Value) is { } cloudDefault)
        {
            return provider.GetRequiredKeyedService<IEmbeddingGenerator<string, Embedding<float>>>(cloudDefault.Id);
        }

        var local = KnownModels.EmbeddingGemma;
        if (!provider.GetServices<ILocalRuntime>().Any(static r => r.Id == RuntimeId.Ollama) && options?.OllamaEndpoint is null)
        {
            throw new InvalidOperationException($"No embedding model is configured. Enable a local Ollama runtime for {local.Id}, or configure a cloud embedding provider.");
        }

        return provider.GetRequiredKeyedService<IEmbeddingGenerator<string, Embedding<float>>>(local.Id);
    }
}
