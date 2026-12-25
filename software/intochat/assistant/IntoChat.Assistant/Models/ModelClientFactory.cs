using System.ClientModel;
using IntoChat.Capabilities.Http;
using IntoChat.AI.Agents;
using IntoChat.AI.Models.Anthropic;
using IntoChat.AI.Models.AzureFoundry;
using IntoChat.Devices.Runtimes.LlamaCpp;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OpenAI;

namespace IntoChat.AI.Models;

public sealed class ModelClientFactory
{
    private static readonly Uri DefaultOllamaUri = new("http://127.0.0.1:11434/v1");
    private static readonly Uri DefaultLlamaCppUri = new("http://127.0.0.1:8080/v1");
    private static readonly AiProvider[] CloudFallbackOrder =
    [
        AiProvider.Host, AiProvider.AzureFoundry, AiProvider.OpenAI, AiProvider.Anthropic,
        AiProvider.Google, AiProvider.OpenRouter, AiProvider.XAI,
    ];

    private readonly ICredentialResolver _credentials;
    private readonly ICliProcessRunner _cliRunner;
    private readonly CliToolDiscovery _cliDiscovery;
    private readonly EgressHost _egressHost;
    private readonly AzureFoundryProviderFactory _foundryFactory;
    private readonly Func<string, CancellationToken, Task<Uri>>? _ensureLlamaCppEndpoint;
    private readonly ILogger<ModelClientFactory>? _logger;

    public ModelClientFactory(
        ICredentialResolver credentials,
        ICliProcessRunner cliRunner,
        CliToolDiscovery? cliDiscovery = null,
        EgressHost? egressHost = null,
        Func<string, CancellationToken, Task<Uri>>? ensureLlamaCppEndpoint = null,
        ILogger<ModelClientFactory>? logger = null)
    {
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        _cliRunner = cliRunner ?? throw new ArgumentNullException(nameof(cliRunner));
        _cliDiscovery = cliDiscovery ?? new CliToolDiscovery();
        _egressHost = egressHost ?? EgressHost.OwnMachine;
        _foundryFactory = new AzureFoundryProviderFactory();
        _ensureLlamaCppEndpoint = ensureLlamaCppEndpoint;
        _logger = logger;
    }

    public async Task<IChatClient> CreateAsync(ModelCard card, BrainId? brainId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        var inner = await CreateInnerAsync(card, brainId, ct).ConfigureAwait(false);
        return card.Where == Where.Device
            ? new DeviceFailoverChatClient(inner, new ModelClientCloudFallbackResolver(this, brainId, card))
            : inner;
    }

    public async Task<bool> IsProviderReadyAsync(AiProvider provider, BrainId? brainId, CancellationToken ct = default)
    {
        if (CliToolDiscovery.IsCliProvider(provider))
        {
            return _cliDiscovery.Probe(provider).IsInstalled;
        }

        if (provider == AiProvider.AzureFoundry)
        {
            return await _foundryFactory.IsConfiguredAsync(_credentials, brainId, ct).ConfigureAwait(false);
        }

        if (provider is AiProvider.Ollama or AiProvider.LlamaCpp)
        {
            return _egressHost.LoopbackReachable;
        }

        var creds = await _credentials.ResolveAsync(brainId, provider, ct).ConfigureAwait(false);
        return creds.IsConfigured;
    }

    private async Task<IChatClient> CreateInnerAsync(ModelCard card, BrainId? brainId, CancellationToken ct)
    {
        if (CliToolDiscovery.IsCliProvider(card.Provider))
        {
            var cli = new CliSubscriptionChatClient(card.Provider, card.Id.Value, _cliDiscovery, _cliRunner);
            return new ToolCallRecoveryChatClient(cli, _logger);
        }

        return card.Provider switch
        {
            AiProvider.AzureFoundry => await _foundryFactory.CreateChatClient(card, _egressHost, _credentials, brainId, ct).ConfigureAwait(false),
            AiProvider.Anthropic => await CreateAnthropicAsync(card, brainId, ct).ConfigureAwait(false),
            AiProvider.Ollama => await CreateOllamaAsync(card, brainId, ct).ConfigureAwait(false),
            AiProvider.LlamaCpp => CreateLlamaCpp(card, brainId),
            AiProvider.Host or AiProvider.OpenAI or AiProvider.Google or AiProvider.XAI or AiProvider.OpenRouter or AiProvider.OpenAICompatible
                => await CreateOpenAiCompatibleAsync(card, brainId, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Provider '{card.Provider}' is not supported for chat inference."),
        };
    }

    private async Task<IChatClient> CreateAnthropicAsync(ModelCard card, BrainId? brainId, CancellationToken ct)
    {
        var creds = await RequireCredentialsAsync(card.Provider, brainId, ct).ConfigureAwait(false);
        var endpoint = string.IsNullOrWhiteSpace(creds.Endpoint) ? "https://api.anthropic.com" : creds.Endpoint;
        return new AnthropicMessagesChatClient(ProviderEndpointHttp.Client(_egressHost), creds.ApiKey!, endpoint, card.Id.Value);
    }

    private async Task<IChatClient> CreateOpenAiCompatibleAsync(ModelCard card, BrainId? brainId, CancellationToken ct)
    {
        var creds = await RequireCredentialsAsync(card.Provider, brainId, ct).ConfigureAwait(false);
        var baseUri = ResolveOpenAiBaseUri(card.Provider, creds.Endpoint);
        var client = new OpenAIClient(new ApiKeyCredential(creds.ApiKey!), ProviderEndpointHttp.OpenAI(_egressHost, baseUri));
        return client.GetChatClient(card.Id.Value).AsIChatClient();
    }

    private async Task<IChatClient> CreateOllamaAsync(ModelCard card, BrainId? brainId, CancellationToken ct)
    {
        var creds = await _credentials.ResolveAsync(brainId, AiProvider.Ollama, ct).ConfigureAwait(false);
        var baseUri = NormalizeV1Uri(creds.Endpoint, DefaultOllamaUri);
        var client = new OpenAIClient(new ApiKeyCredential("local"), ProviderEndpointHttp.OpenAI(_egressHost, baseUri));
        return new ToolCallRecoveryChatClient(client.GetChatClient(card.Id.Value).AsIChatClient(), _logger);
    }

    private IChatClient CreateLlamaCpp(ModelCard card, BrainId? brainId)
    {
        var lazy = new LazyLlamaCppChatClient(card.Id.Value, token => ResolveLlamaCppEndpointAsync(card.Id.Value, brainId, token));
        return new ToolCallRecoveryChatClient(lazy, _logger);
    }

    private async Task<Uri> ResolveLlamaCppEndpointAsync(string modelId, BrainId? brainId, CancellationToken ct)
    {
        if (_ensureLlamaCppEndpoint is not null)
        {
            return await _ensureLlamaCppEndpoint(modelId, ct).ConfigureAwait(false);
        }

        var creds = await _credentials.ResolveAsync(brainId, AiProvider.LlamaCpp, ct).ConfigureAwait(false);
        return NormalizeV1Uri(creds.Endpoint, DefaultLlamaCppUri);
    }

    private async Task<(IChatClient Client, ChatOptions? Options)> ResolveCloudFallbackAsync(
        BrainId? brainId,
        ModelCard failedLocalCard,
        ChatOptions? options,
        CancellationToken ct)
    {
        var fallbackCard = await FindFallbackCardAsync(brainId, ct).ConfigureAwait(false)
            ?? throw new NoProviderConfiguredException(
                $"Local model '{failedLocalCard.Id.Value}' is unavailable and no cloud or CLI fallback provider is configured.");
        var client = await CreateInnerAsync(fallbackCard, brainId, ct).ConfigureAwait(false);
        var fallbackOptions = options?.Clone();
        fallbackOptions?.ModelId = fallbackCard.Id.Value;
        return (client, fallbackOptions);
    }

    private async Task<ModelCard?> FindFallbackCardAsync(BrainId? brainId, CancellationToken ct)
    {
        foreach (var provider in CloudFallbackOrder)
        {
            if (await IsProviderReadyAsync(provider, brainId, ct).ConfigureAwait(false))
            {
                return DefaultCardForProvider(provider);
            }
        }

        foreach (var status in _cliDiscovery.ProbeAll())
        {
            if (status.IsInstalled) { return DefaultCardForProvider(status.Provider); }
        }

        return null;
    }

    private async Task<ResolvedCredentials> RequireCredentialsAsync(AiProvider provider, BrainId? brainId, CancellationToken ct)
    {
        var creds = await _credentials.ResolveAsync(brainId, provider, ct).ConfigureAwait(false);
        if (!creds.IsConfigured)
        {
            throw new NoProviderConfiguredException($"Provider '{provider}' requires an API key.");
        }
        return creds;
    }

    private static Uri? ResolveOpenAiBaseUri(AiProvider provider, string? configuredEndpoint)
    {
        if (!string.IsNullOrWhiteSpace(configuredEndpoint)) { return new Uri(configuredEndpoint, UriKind.Absolute); }
        return provider switch
        {
            AiProvider.Host => new Uri(VaultCredentialResolver.DefaultCloudProEndpoint),
            AiProvider.Google => new Uri("https://generativelanguage.googleapis.com/v1beta/openai/"),
            AiProvider.XAI => new Uri("https://api.x.ai/v1"),
            AiProvider.OpenRouter => new Uri("https://openrouter.ai/api/v1"),
            _ => null,
        };
    }

    private static Uri NormalizeV1Uri(string? endpoint, Uri fallback)
    {
        if (string.IsNullOrWhiteSpace(endpoint)) { return fallback; }
        var trimmed = endpoint.Trim().TrimEnd('/');
        if (!trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) { trimmed += "/v1"; }
        return new Uri(trimmed, UriKind.Absolute);
    }

    internal static ModelCard DefaultCardForProvider(AiProvider provider) => provider switch
    {
        AiProvider.Host => KnownModels.CloudProDefault,
        AiProvider.AzureFoundry => KnownModels.FoundryDeepSeekV41Flash,
        AiProvider.OpenAI => new ModelCard(new("gpt-4o-mini"), AiProvider.OpenAI, "GPT-4o", "GPT-4o Mini", Where.Cloud, Abilities.Text | Abilities.Tools, Tier.Fast),
        AiProvider.Anthropic => new ModelCard(new("claude-sonnet-4-6"), AiProvider.Anthropic, "Claude", "Claude Sonnet 4.6", Where.Cloud, Abilities.Text | Abilities.Tools, Tier.Balanced),
        AiProvider.Google => new ModelCard(new("gemini-2.5-flash"), AiProvider.Google, "Gemini", "Gemini 2.5 Flash", Where.Cloud, Abilities.Text | Abilities.Tools, Tier.Fast),
        AiProvider.XAI => new ModelCard(new("grok-3-mini"), AiProvider.XAI, "Grok", "Grok 3 Mini", Where.Cloud, Abilities.Text | Abilities.Tools, Tier.Fast),
        AiProvider.OpenRouter => KnownModels.DeepSeekV41Flash,
        AiProvider.GeminiCli => KnownModels.GeminiCliPro,
        AiProvider.Antigravity => KnownModels.GeminiNeon,
        AiProvider.ClaudeCli => KnownModels.ClaudeCliSonnet,
        AiProvider.CodexCli => KnownModels.CodexCliGpt54,
        AiProvider.Ollama => KnownModels.Qwen3Abliterated14B,
        AiProvider.LlamaCpp => KnownModels.Qwen25Coder14BUncensored,
        _ => KnownModels.FoundryDeepSeekV41Flash,
    };

    private sealed class ModelClientCloudFallbackResolver(
        ModelClientFactory factory,
        BrainId? brainId,
        ModelCard failedLocalCard) : ICloudFallbackResolver
    {
        public Task<(IChatClient Client, ChatOptions? Options)> ResolveAsync(
            string reason,
            ChatOptions? options,
            CancellationToken ct = default)
            => factory.ResolveCloudFallbackAsync(brainId, failedLocalCard, options, ct);
    }
}
