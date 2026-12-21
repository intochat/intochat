using System.ClientModel;
using DigitalBrain.Capabilities.Connections.Integrations;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models.Anthropic;
using IntoChat.OS.Modules.AI.Models.AzureFoundry;
using Microsoft.Extensions.AI;
using OpenAI;

namespace IntoChat.OS.Modules.AI.Models;

internal static class ProviderFactoryRegistry
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(5);
    private static readonly AzureFoundryProviderFactory Foundry = new();

    internal static bool Supports(AiProvider provider)
        => provider is AiProvider.OpenAI
            or AiProvider.Anthropic
            or AiProvider.Google
            or AiProvider.XAI
            or AiProvider.OpenRouter
            or AiProvider.AzureFoundry
            or AiProvider.Antigravity
            or AiProvider.ClaudeCli
            or AiProvider.CodexCli;

    internal static Task<bool> IsConfiguredAsync(
        AiProvider provider,
        AIOptions configuration,
        IAiCredentials credentials,
        CancellationToken ct = default)
    {
        if (provider == AiProvider.AzureFoundry)
        {
            return Foundry.IsConfigured(configuration, credentials, ct);
        }

        if (provider is AiProvider.Antigravity or AiProvider.ClaudeCli or AiProvider.CodexCli)
        {
            return IsCliProviderConfiguredAsync(provider, credentials, ct);
        }

        return Supports(provider)
            ? credentials.IsReady(AiIntegrations.IdOf(provider), ct)
            : Task.FromResult(false);
    }

    private static async Task<bool> IsCliProviderConfiguredAsync(AiProvider provider, IAiCredentials credentials, CancellationToken ct)
    {
        var (binary, integrationId) = provider switch
        {
            AiProvider.Antigravity => ("agy", "antigravity"),
            AiProvider.ClaudeCli => ("claude", "claude-cli"),
            _ => ("codex", "codex-cli"),
        };
        if (!File.Exists(ExecutableLocator.Resolve(binary))) { return false; }

        var root = credentials is BrainAwareCredentials aware ? aware.Deployment : credentials;
        return root is RegistrationCredentials || await credentials.IsReady(integrationId, ct).ConfigureAwait(false);
    }

    internal static async Task<IChatClient> CreateChatClientAsync(
        AiProvider provider,
        string model,
        AIOptions configuration,
        IAiCredentials credentials,
        string? endpoint = null,
        CancellationToken ct = default)
    {
        return provider switch
        {
            AiProvider.AzureFoundry => await Foundry.CreateChatClient(model, configuration, credentials, endpoint, ct).ConfigureAwait(false),
            AiProvider.Anthropic => await CreateAnthropicChatClientAsync(model, configuration, credentials, endpoint, ct).ConfigureAwait(false),
            AiProvider.OpenAI or AiProvider.Google or AiProvider.XAI or AiProvider.OpenRouter
                => await CreateOpenAiChatClientAsync(provider, model, configuration, credentials, endpoint, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Provider '{provider}' does not have a registered cloud factory."),
        };
    }

    internal static async Task<IEmbeddingGenerator<string, Embedding<float>>> CreateEmbeddingGenerator(
        ModelCard card,
        AIOptions configuration,
        IAiCredentials credentials,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Provider == AiProvider.AzureFoundry)
        {
            return await Foundry.CreateEmbeddingGenerator(card, configuration, credentials, ct).ConfigureAwait(false);
        }

        if (card.Provider == AiProvider.Anthropic)
        {
            throw new NotSupportedException("Anthropic does not provide embedding models.");
        }

        var client = await CreateOpenAiClientAsync(card.Provider, configuration, credentials, null, ct).ConfigureAwait(false);
        return client.GetEmbeddingClient(card.Id.Value).AsIEmbeddingGenerator();
    }

    private static async Task<IChatClient> CreateAnthropicChatClientAsync(
        string model,
        AIOptions configuration,
        IAiCredentials credentials,
        string? endpoint,
        CancellationToken ct)
    {
        var integrationId = AiIntegrations.IdOf(AiProvider.Anthropic);
        var material = await credentials.MaterializeAsync(integrationId, ct).ConfigureAwait(false);
        var uri = ResolveEndpoint(AiProvider.Anthropic, configuration, material.Snapshot, endpoint);
        var baseUrl = ProviderEndpointHttp.Require(uri, configuration).OriginalString;
        var httpClient = ProviderEndpointHttp.Client(configuration);
        return new AnthropicMessagesChatClient(
            httpClient,
            material.Values[AiIntegrations.ApiKeyField],
            baseUrl,
            model,
            disposeHttp: false);
    }

    private static async Task<IChatClient> CreateOpenAiChatClientAsync(
        AiProvider provider,
        string model,
        AIOptions configuration,
        IAiCredentials credentials,
        string? endpoint,
        CancellationToken ct)
    {
        var client = await CreateOpenAiClientAsync(provider, configuration, credentials, endpoint, ct).ConfigureAwait(false);
        var builder = new ChatClientBuilder(client.GetChatClient(model).AsIChatClient());
        if (provider is AiProvider.OpenAI && model.StartsWith("gpt-5.6", StringComparison.OrdinalIgnoreCase))
        {
            builder.ConfigureOptions(static options =>
            {
                if (options.Tools is { Count: > 0 } && options.Reasoning is null)
                {
                    options.Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None };
                }
            });
        }

        return builder.UseStreamingUsage().Build();
    }

    private static async Task<OpenAIClient> CreateOpenAiClientAsync(
        AiProvider provider,
        AIOptions configuration,
        IAiCredentials credentials,
        string? pinnedEndpoint,
        CancellationToken ct)
    {
        var integrationId = AiIntegrations.IdOf(provider);
        var material = await credentials.MaterializeAsync(integrationId, ct).ConfigureAwait(false);
        var endpoint = ResolveEndpoint(provider, configuration, material.Snapshot, pinnedEndpoint);
        var options = new OpenAIClientOptions
        {
            NetworkTimeout = RequestTimeout,
            Endpoint = ProviderEndpointHttp.Require(endpoint, configuration),
            Transport = ProviderEndpointHttp.Transport(configuration),
        };
        return new OpenAIClient(new ApiKeyCredential(material.Values[AiIntegrations.ApiKeyField]), options);
    }

    private static Uri ResolveEndpoint(AiProvider provider, AIOptions configuration, IntegrationSnapshot snapshot, string? pinned)
    {
        var declared = configuration.Provider(provider).Endpoint is { Length: > 0 } value ? value : null;
        return new Uri(pinned is { Length: > 0 }
            ? pinned
            : snapshot.Settings.GetValueOrDefault(AiIntegrations.EndpointField)
                ?? declared
                ?? AiIntegrations.DefaultEndpointOf(provider));
    }
}
