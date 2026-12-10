namespace IntoChat.OS.Modules.AI.Models;

public sealed record FoundryDeploymentSpec(
    string DeploymentName,
    string Format,
    string ModelName,
    string? Version,
    string SkuName = "GlobalStandard",
    int Capacity = 50);

/// <summary>
/// Single strongly-typed AI Preset Catalog shared across IntoChat.OS Kernel, AppHost, Settings, and Cloud Pulumi deployments.
/// Eliminates the 5 competing model-id writers and guarantees zero-key Entra ID Azure AI Foundry deployments out of the box.
/// </summary>
public sealed record ModelPreset(
    string Id,
    string DisplayName,
    AiProvider PrimaryProvider,
    IReadOnlyDictionary<ModelRole, ModelId> Roles,
    IReadOnlyList<FoundryDeploymentSpec> RequiredFoundryDeployments)
{
    public static ModelPreset AzureFoundryDefault { get; } = new(
        Id: "azure-foundry-default",
        DisplayName: "Azure AI Foundry (Zero-Key Managed Identity)",
        PrimaryProvider: AiProvider.AzureFoundry,
        Roles: new Dictionary<ModelRole, ModelId>
        {
            [ModelRole.Chat] = KnownModels.FoundryDeepSeekV41Flash.Id,
            [ModelRole.Fast] = KnownModels.FoundryGpt54Mini.Id,
            [ModelRole.Think] = KnownModels.FoundryO4Mini.Id,
            [ModelRole.Hear] = KnownModels.FoundryGpt4oMiniTranscribe.Id,
            [ModelRole.Speak] = KnownModels.FoundryGpt4oMiniTts.Id,
            [ModelRole.Talk] = KnownModels.FoundryGptRealtime.Id,
            [ModelRole.Embed] = KnownModels.FoundryTextEmbedding3Small.Id,
            [ModelRole.Image] = KnownModels.FoundryGptImage1.Id,
        },
        RequiredFoundryDeployments:
        [
            new("DeepSeek-V4.1-Flash",    "DeepSeek",   "DeepSeek-V4.1-Flash",    "2026-09-10", "GlobalStandard",   30),
            new("gpt-5.4-mini",           "OpenAI",     "gpt-5.4-mini",           "2026-03-17", "DataZoneStandard", 50),
            new("o4-mini",                "OpenAI",     "o4-mini",                "2025-04-16", "GlobalStandard",   30),
            new("gpt-4o-mini-transcribe", "OpenAI",     "gpt-4o-mini-transcribe", "2025-12-15", "GlobalStandard",   50),
            new("gpt-4o-transcribe",      "OpenAI",     "gpt-4o-transcribe",      "2025-03-20", "GlobalStandard",   50),
            new("gpt-4o-mini-tts",        "OpenAI",     "gpt-4o-mini-tts",        "2025-03-20", "GlobalStandard",   30),
            new("gpt-realtime",           "OpenAI",     "gpt-realtime",           "2025-08-28", "GlobalStandard",   20),
            new("text-embedding-3-small", "OpenAI",     "text-embedding-3-small", "1",          "GlobalStandard",   120),
            new("gpt-image-1",            "OpenAI",     "gpt-image-1",            "2025-04-15", "GlobalStandard",   10),
        ]);

    public static ModelPreset AzureFoundryEconomy { get; } = AzureFoundryDefault with
    {
        Id = "azure-foundry-economy",
        DisplayName = "Azure AI Foundry Economy",
        Roles = new Dictionary<ModelRole, ModelId>(AzureFoundryDefault.Roles)
        {
            [ModelRole.Chat] = KnownModels.FoundryDeepSeekV41Flash.Id,
            [ModelRole.Think] = KnownModels.FoundryGpt54Mini.Id,
            [ModelRole.Fast] = KnownModels.FoundryGpt4oMini.Id,
        },
    };

    public static ModelPreset LocalSelfHosted { get; } = new(
        Id: "local-self-hosted",
        DisplayName: "Local Device Stack (Ollama + Sherpa/Whisper)",
        PrimaryProvider: AiProvider.Ollama,
        Roles: new Dictionary<ModelRole, ModelId>
        {
            [ModelRole.Chat] = KnownModels.Gemma412B.Id,
            [ModelRole.Think] = KnownModels.Gemma412B.Id,
            [ModelRole.Fast] = KnownModels.Gemma4.Id,
            [ModelRole.Embed] = KnownModels.EmbeddingGemma.Id,
            [ModelRole.Hear] = KnownModels.WhisperLargeV3Turbo.Id,
            [ModelRole.Speak] = KnownModels.Kokoro82M.Id,
        },
        RequiredFoundryDeployments: []);

    public static IReadOnlyList<ModelPreset> All { get; } =
    [
        AzureFoundryDefault,
        AzureFoundryEconomy,
        LocalSelfHosted,
    ];

    public static ModelPreset Resolve(string? id)
        => All.FirstOrDefault(p => string.Equals(p.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? AzureFoundryDefault;

    public static string DeploymentNameOf(string modelId)
        => modelId.StartsWith("foundry/", StringComparison.OrdinalIgnoreCase)
            ? modelId["foundry/".Length..]
            : modelId;

    public void ValidateDeploymentsCoverRoles()
    {
        if (RequiredFoundryDeployments.Count == 0) { return; }
        var deployed = RequiredFoundryDeployments
            .Select(static d => d.DeploymentName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var (role, modelId) in Roles)
        {
            var dep = DeploymentNameOf(modelId.Value);
            if (!deployed.Contains(dep))
            {
                throw new InvalidOperationException($"Preset '{Id}' role '{role}' model '{modelId.Value}' has no deployment in RequiredFoundryDeployments.");
            }
        }
    }
}
