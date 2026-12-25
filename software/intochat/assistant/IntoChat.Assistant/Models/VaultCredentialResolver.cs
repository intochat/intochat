using Microsoft.Extensions.Configuration;

namespace IntoChat.Modules.AI.Models;

public sealed class VaultCredentialResolver(
    IConfiguration configuration,
    Func<string, string?>? envLookup = null) : ICredentialResolver
{
    private const string ProvidersPrefix = "IntoChatOS:Software:intochat:assistant:Providers";
    private readonly Func<string, string?> _env = envLookup ?? Environment.GetEnvironmentVariable;

    public ValueTask<ResolvedCredentials> ResolveAsync(
        BrainId? brainId,
        AiProvider provider,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var section = configuration.GetSection($"{ProvidersPrefix}:{provider}");
        var apiKey = FirstNonEmpty(section["ApiKey"], ResolveEnvApiKey(provider));
        var endpoint = FirstNonEmpty(section["Endpoint"], ResolveEnvEndpoint(provider));
        return ValueTask.FromResult(new ResolvedCredentials(apiKey, endpoint));
    }

    private string? ResolveEnvApiKey(AiProvider provider) => provider switch
    {
        AiProvider.OpenAI => FirstNonEmpty(_env("OPENAI_API_KEY"), _env("OpenAI__ApiKey")),
        AiProvider.Anthropic => FirstNonEmpty(_env("ANTHROPIC_API_KEY"), _env("Anthropic__ApiKey")),
        AiProvider.Google => FirstNonEmpty(_env("GOOGLE_API_KEY"), _env("Google__ApiKey")),
        AiProvider.XAI => FirstNonEmpty(_env("XAI_API_KEY"), _env("XAI__ApiKey")),
        AiProvider.OpenRouter => FirstNonEmpty(_env("OPENROUTER_API_KEY"), _env("OpenRouter__ApiKey")),
        AiProvider.AzureFoundry => FirstNonEmpty(_env("AZURE_FOUNDRY_API_KEY"), _env("AzureFoundry__ApiKey")),
        _ => null,
    };

    private string? ResolveEnvEndpoint(AiProvider provider) => provider switch
    {
        AiProvider.AzureFoundry => FirstNonEmpty(_env("AZURE_FOUNDRY_ENDPOINT"), _env("AzureFoundry__Endpoint")),
        AiProvider.Ollama => FirstNonEmpty(_env("OLLAMA_HOST"), _env("Ollama__Endpoint")),
        AiProvider.LlamaCpp => FirstNonEmpty(_env("LLAMACPP_ENDPOINT"), _env("LlamaCpp__Endpoint")),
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
