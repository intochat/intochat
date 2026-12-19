using IntoChat.OS.Apps.Settings.Sections;

namespace IntoChat.OS.Apps.Settings.Fields;

/// <summary>Where an active provider credential is sourced from.</summary>
internal enum CredentialSource
{
    Unset,
    Vault,
    WorkspaceManaged,
}

/// <summary>Domain descriptor for a supported AI or search provider credential.</summary>
internal sealed record ProviderCredentialDescriptor(
    string Id,
    string DisplayName,
    string ModelsSummary,
    string SecretName,
    string Placeholder,
    string? HostFallbackEnvVar = null);

/// <summary>
/// Single source of truth for provider API key metadata and credential-source resolution.
/// Keeps infrastructure environment probes out of SDUI view renderers.
/// </summary>
internal static class ProviderCredentialCatalog
{
    public static readonly ProviderCredentialDescriptor[] All =
    [
        new("anthropic", "Anthropic", "Claude Sonnet & Opus models", "ANTHROPIC_API_KEY", "sk-ant-…", "Anthropic__ApiKey"),
        new("openai", "OpenAI", "GPT-5 & reasoning models", "OPENAI_API_KEY", "sk-…", "OpenAI__ApiKey"),
        new("google", "Google Gemini", "Gemini Pro, Flash, TTS & Live models", "GOOGLE_API_KEY", "AIza…", "Google__ApiKey"),
        new("openrouter", "OpenRouter", "DeepSeek, Qwen, GLM, Kimi & MiniMax models", "OPENROUTER_API_KEY", "sk-or-…"),
        new("xai", "xAI", "Grok models", "XAI_API_KEY", "xai-…"),
        new("brave", "Brave Search", "Web search for agents · ≈ $5 per 1,000 searches", "BRAVE_API_KEY", "BSA…"),
        new("tavily", "Tavily", "Web search for agents · 1,000 free per month", "TAVILY_API_KEY", "tvly-…"),
    ];

    public static CredentialSource ResolveSource(
        ModelsBillingSettingsState state,
        ProviderCredentialDescriptor descriptor,
        Func<string, string?>? readHostEnv = null)
    {
        if (SettingsProviderProjection.IsSecretConfigured(state, descriptor.SecretName))
        {
            return CredentialSource.Vault;
        }

        var env = readHostEnv ?? Environment.GetEnvironmentVariable;
        if (!string.IsNullOrWhiteSpace(env(descriptor.SecretName)))
        {
            return CredentialSource.WorkspaceManaged;
        }

        if (!string.IsNullOrWhiteSpace(descriptor.HostFallbackEnvVar)
            && !string.IsNullOrWhiteSpace(env(descriptor.HostFallbackEnvVar)))
        {
            return CredentialSource.WorkspaceManaged;
        }

        return CredentialSource.Unset;
    }
}
