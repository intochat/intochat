using IntoChat.Sdk.AI.Agents;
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
    bool RequiresApiKey,
    string? IdPrefix = null);

public static class ProviderTable
{
    public static readonly IReadOnlyList<ProviderInfo> All =
    [
        new(AiProvider.Ollama, "Ollama", ModelSection.Local, RequiresApiKey: false),
        new(AiProvider.LlamaCpp, "llama.cpp", ModelSection.Local, RequiresApiKey: false),
        new(AiProvider.FoundryLocal, "Foundry Local", ModelSection.Local, RequiresApiKey: false),
        new(AiProvider.SherpaOnnx, "Sherpa ONNX", ModelSection.Local, RequiresApiKey: false),
        new(AiProvider.Antigravity, "Antigravity", ModelSection.Agent, RequiresApiKey: false, IdPrefix: "antigravity/"),
        new(AiProvider.ClaudeCli, "Claude Code CLI", ModelSection.Agent, RequiresApiKey: false, IdPrefix: "claude-cli/"),
        new(AiProvider.CodexCli, "Codex CLI", ModelSection.Agent, RequiresApiKey: false, IdPrefix: "codex-cli/"),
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

    /// <summary>The command-line provider that owns a prefixed model id.</summary>
    public static ProviderInfo? CommandLineProviderOf(string? modelId)
        => modelId is null
            ? null
            : All.FirstOrDefault(p => p.IdPrefix is not null && modelId.StartsWith(p.IdPrefix, StringComparison.OrdinalIgnoreCase));

    public static AiProvider[] ProvidersIn(params ModelSection[] sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        return [.. All.Where(p => sections.Contains(p.Section)).Select(static p => p.Id)];
    }
}
