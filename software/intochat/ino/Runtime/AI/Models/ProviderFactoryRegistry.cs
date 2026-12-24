using System.ClientModel;
using IntoChat.Capabilities.Connections.Integrations;
using IntoChat.Capabilities.Http;
using IntoChat.Host.Execution;
using IntoChat.Modules.AI.Models.Anthropic;
using IntoChat.Modules.AI.Models.AzureFoundry;
using Microsoft.Extensions.AI;
using OpenAI;

namespace IntoChat.Modules.AI.Models;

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

    internal static async Task<bool> IsConfiguredAsync(
        AiProvider provider,
        BrainId? brainId,
        ICredentialResolver credentials,
        CancellationToken ct = default)
    {
        if (provider == AiProvider.AzureFoundry)
        {
            return await Foundry.IsConfiguredAsync(credentials, brainId, ct).ConfigureAwait(false);
        }

        if (provider is AiProvider.Antigravity or AiProvider.ClaudeCli or AiProvider.CodexCli)
        {
            var binary = provider switch
            {
                AiProvider.Antigravity => "agy",
                AiProvider.ClaudeCli => "claude",
                _ => "codex",
            };
            return File.Exists(ExecutableLocator.Resolve(binary));
        }

        return Supports(provider) && (await credentials.ResolveAsync(brainId, provider, ct).ConfigureAwait(false)).IsConfigured;
    }

    internal static async Task<IChatClient> CreateChatClientAsync(
        AiProvider provider,
        string model,
        EgressHost egressHost,
        ICredentialResolver credentials,
        BrainId? brainId = null,
        string? endpoint = null,
        CancellationToken ct = default)
    {
        return provider switch
        {
            AiProvider.AzureFoundry => await Foundry.CreateChatClient(model, egressHost, credentials, brainId, endpoint, ct).ConfigureAwait(false),
            AiProvider.Anthropic => await CreateAnthropicChatClientAsync(model, egressHost, credentials, brainId, endpoint, ct).ConfigureAwait(false),
            AiProvider.OpenAI or AiProvider.Google or AiProvider.XAI or AiProvider.OpenRouter
                => await CreateOpenAiChatClientAsync(provider, model, egressHost, credentials, brainId, endpoint, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Provider '{provider}' does not have a registered cloud factory."),
        };
    }

    internal static async Task<IEmbeddingGenerator<string, Embedding<float>>> CreateEmbeddingGenerator(
        ModelCard card,
        EgressHost egressHost,
        ICredentialResolver credentials,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Provider == AiProvider.AzureFoundry)
        {
            return await Foundry.CreateEmbeddingGenerator(card, egressHost, credentials, ct).ConfigureAwait(false);
        }

        if (card.Provider == AiProvider.Anthropic)
        {
            throw new NotSupportedException("Anthropic does not provide embedding models.");
        }

        var client = await CreateOpenAiClientAsync(card.Provider, egressHost, credentials, null, null, ct).ConfigureAwait(false);
        return client.GetEmbeddingClient(card.Id.Value).AsIEmbeddingGenerator();
    }

    private static async Task<IChatClient> CreateAnthropicChatClientAsync(
        string model,
        EgressHost egressHost,
        ICredentialResolver credentials,
        BrainId? brainId,
        string? endpoint,
        CancellationToken ct)
    {
        var resolved = await RequireCredentialsAsync(credentials, brainId, AiProvider.Anthropic, ct).ConfigureAwait(false);
        var uri = ResolveEndpoint(AiProvider.Anthropic, resolved.Endpoint, endpoint);
        var baseUrl = ProviderEndpointHttp.Require(uri, egressHost).OriginalString;
        var httpClient = ProviderEndpointHttp.Client(egressHost);
        return new AnthropicMessagesChatClient(
            httpClient,
            resolved.ApiKey!,
            baseUrl,
            model,
            disposeHttp: false);
    }

    private static async Task<IChatClient> CreateOpenAiChatClientAsync(
        AiProvider provider,
        string model,
        EgressHost egressHost,
        ICredentialResolver credentials,
        BrainId? brainId,
        string? endpoint,
        CancellationToken ct)
    {
        var client = await CreateOpenAiClientAsync(provider, egressHost, credentials, brainId, endpoint, ct).ConfigureAwait(false);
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

        return builder
            .ConfigureOptions(static options =>
            {
                options.AdditionalProperties ??= [];
                options.AdditionalProperties.TryAdd("stream_options", new Dictionary<string, object?> { ["include_usage"] = true });
            })
            .Build();
    }

    private static async Task<OpenAIClient> CreateOpenAiClientAsync(
        AiProvider provider,
        EgressHost egressHost,
        ICredentialResolver credentials,
        BrainId? brainId,
        string? pinnedEndpoint,
        CancellationToken ct)
    {
        var resolved = await RequireCredentialsAsync(credentials, brainId, provider, ct).ConfigureAwait(false);
        var endpoint = ResolveEndpoint(provider, resolved.Endpoint, pinnedEndpoint);
        var options = new OpenAIClientOptions
        {
            NetworkTimeout = RequestTimeout,
            Endpoint = ProviderEndpointHttp.Require(endpoint, egressHost),
            Transport = ProviderEndpointHttp.Transport(egressHost),
        };
        return new OpenAIClient(new ApiKeyCredential(resolved.ApiKey!), options);
    }

    private static async Task<ResolvedCredentials> RequireCredentialsAsync(
        ICredentialResolver credentials, BrainId? brainId, AiProvider provider, CancellationToken ct)
    {
        var resolved = await credentials.ResolveAsync(brainId, provider, ct).ConfigureAwait(false);
        if (!resolved.IsConfigured)
        {
            throw new ProviderUnavailableException(AiIntegrations.IdOf(provider), IntegrationStatus.Unconfigured.ToString(), [AiIntegrations.ApiKeyField]);
        }

        return resolved;
    }

    private static Uri ResolveEndpoint(AiProvider provider, string? configured, string? pinned)
        => new(pinned is { Length: > 0 }
            ? pinned
            : configured is { Length: > 0 } ? configured : AiIntegrations.DefaultEndpointOf(provider));
}
