using IntoChat.Software.Settings.Internal.Settings.Sections.Ai;
using IntoChat.Software.Settings.Internal.Settings.Sections.Appearance;
using IntoChat.Software.Settings.Internal.Settings.Sections.Apps;
using IntoChat.Software.Settings.Internal.Settings.Sections.Connections;
using IntoChat.Software.Settings.Internal.Settings.Sections.Devices;
using IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;

namespace IntoChat.Software.Settings.Internal.Settings.Fields;

internal enum CredentialSource
{
    Unset,
    Vault,
    WorkspaceManaged,
}

internal sealed record ProviderCredentialDescriptor(
    string Id,
    string DisplayName,
    string ModelsSummary,
    string SecretName,
    string Placeholder,
    string? HostFallbackEnvVar = null);

internal static class ProviderCredentialCatalog
{
    public static readonly ProviderCredentialDescriptor[] All =
    [
        new("anthropic", "Anthropic", "Claude Sonnet & Opus models", "ANTHROPIC_API_KEY", "sk-ant-…", "Anthropic__ApiKey"),
        new("openai", "OpenAI", "GPT-5 & reasoning models", "OPENAI_API_KEY", "sk-…", "OpenAI__ApiKey"),
        new("google", "Google Gemini", "Gemini Pro, Flash, TTS & Live models", "GOOGLE_API_KEY", "AIza…", "Google__ApiKey"),
        new("openrouter", "OpenRouter", "DeepSeek, Qwen, GLM, Kimi & MiniMax models", "OPENROUTER_API_KEY", "sk-or-…", "OpenRouter__ApiKey"),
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

        return !string.IsNullOrWhiteSpace(descriptor.HostFallbackEnvVar) && !string.IsNullOrWhiteSpace(env(descriptor.HostFallbackEnvVar))
            ? CredentialSource.WorkspaceManaged
            : CredentialSource.Unset;
    }
}
