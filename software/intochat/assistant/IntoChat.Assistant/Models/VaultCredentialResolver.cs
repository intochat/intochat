using IntoChat.Capabilities.Secrets;
using IntoChat.Devices.Link;
using Microsoft.Extensions.Configuration;

namespace IntoChat.AI.Models;

public sealed class VaultCredentialResolver(
    IConfiguration configuration,
    ISecrets? secrets = null,
    bool allowEnvironmentFallback = true,
    IDeviceLinkCredentialsProvider? deviceLink = null) : ICredentialResolver
{
    private const string ProvidersPrefix = "IntoChatOS:Software:intochat:assistant:Providers";
    public const string DefaultCloudProEndpoint = "https://api.intochat.io/compute/v1";

    public async ValueTask<ResolvedCredentials> ResolveAsync(
        BrainId? brainId,
        AiProvider provider,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var section = configuration.GetSection($"{ProvidersPrefix}:{provider}");
        var secretApiKey = await TryResolveSecretAsync(provider, ct).ConfigureAwait(false);
        var apiKey = FirstNonEmpty(secretApiKey, section["ApiKey"], ResolveEnvApiKey(provider));
        var endpoint = FirstNonEmpty(section["Endpoint"], ResolveEnvEndpoint(provider));
        if (provider == AiProvider.Host && string.IsNullOrWhiteSpace(apiKey) && deviceLink is not null)
        {
            var linked = await TryResolveDeviceLinkAsync(ct).ConfigureAwait(false);
            apiKey = FirstNonEmpty(apiKey, linked.ApiKey);
            endpoint = FirstNonEmpty(endpoint, linked.Endpoint);
        }

        if (provider == AiProvider.Host && !string.IsNullOrWhiteSpace(apiKey) && string.IsNullOrWhiteSpace(endpoint))
        {
            endpoint = DefaultCloudProEndpoint;
        }

        return new ResolvedCredentials(apiKey, endpoint);
    }

    private async ValueTask<(string? ApiKey, string? Endpoint)> TryResolveDeviceLinkAsync(CancellationToken ct)
    {
        try
        {
            var serverUri = deviceLink!.TryGetServerUri();
            var baseUrl = serverUri is null
                ? DefaultCloudProEndpoint
                : serverUri.ToString().TrimEnd('/') + "/compute/v1";
            var streamUri = new Uri(baseUrl, UriKind.Absolute);
            var creds = await deviceLink.TryCreateStreamCredentialsAsync(streamUri, forceRefresh: false, ct).ConfigureAwait(false);
            if (creds is null || string.IsNullOrWhiteSpace(creds.AccessToken)) { return (null, null); }
            return (creds.AccessToken.Trim(), baseUrl);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (null, null);
        }
    }

    private async ValueTask<string?> TryResolveSecretAsync(AiProvider provider, CancellationToken ct)
    {
        if (secrets is null) { return null; }
        var slot = $"provider.{provider.ToString().ToLowerInvariant()}.api_key";
        try
        {
            var secretRef = await secrets.Named(slot, ct).ConfigureAwait(false);
            var resolved = await secrets.Resolve(secretRef, ct).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(resolved) ? null : resolved.Trim();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private string? Env(string name)
        => allowEnvironmentFallback ? Environment.GetEnvironmentVariable(name) : null;

    private string? ResolveEnvApiKey(AiProvider provider) => provider switch
    {
        AiProvider.Host => FirstNonEmpty(Env("INTOCHAT_CLOUD_API_KEY"), Env("Host__ApiKey")),
        AiProvider.OpenAI => FirstNonEmpty(Env("OPENAI_API_KEY"), Env("OpenAI__ApiKey")),
        AiProvider.Anthropic => FirstNonEmpty(Env("ANTHROPIC_API_KEY"), Env("Anthropic__ApiKey")),
        AiProvider.Google => FirstNonEmpty(Env("GOOGLE_API_KEY"), Env("Google__ApiKey")),
        AiProvider.XAI => FirstNonEmpty(Env("XAI_API_KEY"), Env("XAI__ApiKey")),
        AiProvider.OpenRouter => FirstNonEmpty(Env("OPENROUTER_API_KEY"), Env("OpenRouter__ApiKey")),
        AiProvider.AzureFoundry => FirstNonEmpty(Env("AZURE_FOUNDRY_API_KEY"), Env("AzureFoundry__ApiKey")),
        _ => null,
    };

    private string? ResolveEnvEndpoint(AiProvider provider) => provider switch
    {
        AiProvider.Host => FirstNonEmpty(Env("INTOCHAT_CLOUD_ENDPOINT"), Env("Host__Endpoint")),
        AiProvider.AzureFoundry => FirstNonEmpty(Env("AZURE_FOUNDRY_ENDPOINT"), Env("AzureFoundry__Endpoint")),
        AiProvider.Ollama => FirstNonEmpty(Env("OLLAMA_HOST"), Env("Ollama__Endpoint")),
        AiProvider.LlamaCpp => FirstNonEmpty(Env("LLAMACPP_ENDPOINT"), Env("LlamaCpp__Endpoint")),
        _ => null,
    };

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value)) { return value.Trim(); }
        }
        return null;
    }
}
