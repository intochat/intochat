using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
namespace IntoChat.Sdk.AI.Models;

public enum ModelSection
{
    Local,
    Agent,
    Cloud,
}

public sealed record ProviderInfo(
    AiProvider Id,
    string DisplayName,
    ModelSection Section,
    bool RequiresApiKey);

public static class ProviderTable
{
    public static readonly IReadOnlyList<ProviderInfo> All =
    [
        new(AiProvider.Ollama, "Ollama", ModelSection.Local, RequiresApiKey: false),
        new(AiProvider.LlamaCpp, "llama.cpp", ModelSection.Local, RequiresApiKey: false),
        new(AiProvider.FoundryLocal, "Foundry Local", ModelSection.Local, RequiresApiKey: false),
        new(AiProvider.SherpaOnnx, "Sherpa ONNX", ModelSection.Local, RequiresApiKey: false),
        new(AiProvider.Antigravity, "Antigravity", ModelSection.Agent, RequiresApiKey: false),
        new(AiProvider.ClaudeCli, "Claude Code CLI", ModelSection.Agent, RequiresApiKey: false),
        new(AiProvider.CodexCli, "Codex CLI", ModelSection.Agent, RequiresApiKey: false),
        new(AiProvider.GeminiCli, "Gemini CLI", ModelSection.Agent, RequiresApiKey: false),
        new(AiProvider.Host, "IntoChat Cloud Pro", ModelSection.Cloud, RequiresApiKey: true),
        new(AiProvider.AzureFoundry, "Azure AI Foundry", ModelSection.Cloud, RequiresApiKey: true),
        new(AiProvider.OpenAI, "OpenAI", ModelSection.Cloud, RequiresApiKey: true),
        new(AiProvider.Anthropic, "Anthropic", ModelSection.Cloud, RequiresApiKey: true),
        new(AiProvider.Google, "Google", ModelSection.Cloud, RequiresApiKey: true),
        new(AiProvider.XAI, "xAI", ModelSection.Cloud, RequiresApiKey: true),
        new(AiProvider.OpenRouter, "OpenRouter", ModelSection.Cloud, RequiresApiKey: true),
    ];

    private static readonly Dictionary<AiProvider, ProviderInfo> ById =
        All.ToDictionary(static p => p.Id);

    public static ProviderInfo? Get(AiProvider provider)
        => ById.TryGetValue(provider, out var info) ? info : null;

    public static AiProvider[] ProvidersIn(params ModelSection[] sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        return [.. All.Where(p => sections.Contains(p.Section)).Select(static p => p.Id)];
    }
}
