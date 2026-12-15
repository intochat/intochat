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
/// Eliminates competing model-id writers and guarantees zero-key Entra ID Azure AI Foundry deployments out of the box.
/// </summary>
public sealed record ModelPreset(
    string Id,
    string DisplayName,
    AiProvider PrimaryProvider,
    IReadOnlyDictionary<ModelRole, ModelId> Roles,
    IReadOnlyList<FoundryDeploymentSpec> RequiredFoundryDeployments)
{
    public const string CustomId = "custom";
    public const string ChineseHybridId = "chinese-cost";
    public const string DevDualId = "dev-dual";
    public const string OpenAiCostId = "openai-cost";
    public const string LocalSelfHostedId = "local-self-hosted";

    /// <summary>
    /// Stock Cloud preset for every user on Day 0: Chinese frontier LLMs (DeepSeek V4.1 Flash, Kimi K3.1 Pro, DeepSeek V3.2)
    /// paired with OpenAI speech-to-text, text-to-speech, realtime voice, and memory embeddings on Azure AI Foundry.
    /// </summary>
    public static ModelPreset ChineseHybridDefault { get; } = new(
        Id: ChineseHybridId,
        DisplayName: "Chinese + OpenAI Voice (Default)",
        PrimaryProvider: AiProvider.AzureFoundry,
        Roles: new Dictionary<ModelRole, ModelId>
        {
            [ModelRole.Chat] = KnownModels.FoundryDeepSeekV41Flash.Id,
            [ModelRole.Think] = KnownModels.FoundryKimiK31Pro.Id,
            [ModelRole.Fast] = KnownModels.FoundryDeepSeekV32.Id,
            [ModelRole.Hear] = KnownModels.FoundryGpt4oMiniTranscribe.Id,
            [ModelRole.Speak] = KnownModels.FoundryGpt4oMiniTts.Id,
            [ModelRole.Talk] = KnownModels.FoundryGptRealtime.Id,
            [ModelRole.Embed] = KnownModels.FoundryTextEmbedding3Small.Id,
            [ModelRole.Image] = KnownModels.FoundryGptImage1.Id,
        },
        RequiredFoundryDeployments:
        [
            new("DeepSeek-V4.1-Flash",    "DeepSeek",   "DeepSeek-V4.1-Flash",    "2026-09-10", "GlobalStandard",   20),
            new("DeepSeek-V3.2",          "DeepSeek",   "DeepSeek-V3.2",          "1",          "GlobalStandard",   20),
            new("Kimi-K3.1-Pro",          "MoonshotAI", "Kimi-K3.1-Pro",          "2026-11-04", "GlobalStandard",   30),
            new("gpt-5.4-mini",           "OpenAI",     "gpt-5.4-mini",           "2026-03-17", "DataZoneStandard", 50),
            new("gpt-4o-mini-transcribe", "OpenAI",     "gpt-4o-mini-transcribe", "2025-12-15", "GlobalStandard",   50),
            new("gpt-4o-transcribe",      "OpenAI",     "gpt-4o-transcribe",      "2025-03-20", "GlobalStandard",   50),
            new("gpt-4o-mini-tts",        "OpenAI",     "tts",                    "001",        "Standard",         3),
            new("gpt-realtime",           "OpenAI",     "gpt-realtime-mini",      "2025-12-15", "GlobalStandard",   20),
            new("text-embedding-3-small", "OpenAI",     "text-embedding-3-small", "1",          "GlobalStandard",   100),
            new("gpt-image-1",            "OpenAI",     "gpt-image-1",            "2025-04-15", "GlobalStandard",   10),
        ]);

    /// <summary>Alias preserved for callers referencing the default Azure AI Foundry stack.</summary>
    public static ModelPreset AzureFoundryDefault => ChineseHybridDefault;

    public static ModelPreset DevDual { get; } = ChineseHybridDefault with
    {
        Id = DevDualId,
        DisplayName = "Dev Dual Stack",
        Roles = new Dictionary<ModelRole, ModelId>(ChineseHybridDefault.Roles)
        {
            [ModelRole.Chat] = KnownModels.FoundryDeepSeekV41Flash.Id,
            [ModelRole.Think] = KnownModels.FoundryKimiK31Pro.Id,
            [ModelRole.Fast] = KnownModels.FoundryGpt54Mini.Id,
        },
    };

    public static ModelPreset OpenAiCost { get; } = ChineseHybridDefault with
    {
        Id = OpenAiCostId,
        DisplayName = "OpenAI Cost-Effective",
        Roles = new Dictionary<ModelRole, ModelId>(ChineseHybridDefault.Roles)
        {
            [ModelRole.Chat] = KnownModels.FoundryGpt54Mini.Id,
            [ModelRole.Think] = KnownModels.FoundryKimiK31Pro.Id,
            [ModelRole.Fast] = KnownModels.FoundryGpt54Mini.Id,
        },
    };

    public static ModelPreset AzureFoundryEconomy => DevDual;

    public static ModelPreset LocalSelfHosted { get; } = new(
        Id: LocalSelfHostedId,
        DisplayName: "Local Device Stack (llama.cpp Qwen + Sherpa/Whisper)",
        PrimaryProvider: AiProvider.LlamaCpp,
        Roles: new Dictionary<ModelRole, ModelId>
        {
            [ModelRole.Chat] = KnownModels.Qwen25Coder14BUncensored.Id,
            [ModelRole.Think] = KnownModels.Qwen25Coder14BUncensored.Id,
            [ModelRole.Fast] = KnownModels.Qwen25Coder14BUncensored.Id,
            [ModelRole.Embed] = KnownModels.EmbeddingGemma.Id,
            [ModelRole.Hear] = KnownModels.WhisperLargeV3Turbo.Id,
            [ModelRole.Speak] = KnownModels.Kokoro82M.Id,
        },
        RequiredFoundryDeployments: []);

    public static IReadOnlyList<ModelPreset> All { get; } =
    [
        ChineseHybridDefault,
        DevDual,
        OpenAiCost,
        LocalSelfHosted,
    ];

    public static ModelPreset Resolve(string? id)
    {
        var trimmed = id?.Trim();
        if (string.Equals(trimmed, "azure-foundry-default", StringComparison.OrdinalIgnoreCase))
        {
            return ChineseHybridDefault;
        }
        if (string.Equals(trimmed, "azure-foundry-economy", StringComparison.OrdinalIgnoreCase))
        {
            return DevDual;
        }

        return All.FirstOrDefault(p => string.Equals(p.Id, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? ChineseHybridDefault;
    }

    /// <summary>
    /// Infers the active UI preset from an explicit <c>ai.stack.preset</c> setting or from the active
    /// <see cref="ModelRole.Chat"/> / <see cref="ModelRole.Think"/> / <see cref="ModelRole.Fast"/> bindings
    /// so Day-0 users see their active stock preset instead of <c>"custom"</c>.
    /// </summary>
    public static string InferPresetId(
        string? explicitPreset,
        IEnumerable<(ModelRole Role, string? SelectedModelId)>? activeRoles,
        bool isCloudTopology = true)
    {
        if (!string.IsNullOrWhiteSpace(explicitPreset))
        {
            var normalized = explicitPreset.Trim().ToLowerInvariant();
            if (normalized is CustomId or ChineseHybridId or DevDualId or OpenAiCostId)
            {
                return normalized;
            }
        }

        var byRole = new Dictionary<ModelRole, string>();
        if (activeRoles is not null)
        {
            foreach (var (role, rawModel) in activeRoles)
            {
                if (string.IsNullOrWhiteSpace(rawModel))
                {
                    continue;
                }

                byRole[role] = CanonicalizeModelId(rawModel);
            }
        }

        if (!byRole.TryGetValue(ModelRole.Chat, out var chat))
        {
            return isCloudTopology ? ChineseHybridId : CustomId;
        }

        byRole.TryGetValue(ModelRole.Think, out var think);
        byRole.TryGetValue(ModelRole.Fast, out var fast);

        if (IsChineseChat(chat)
            && (think is null || IsChineseThink(think))
            && (fast is null || IsChineseFast(fast)))
        {
            return ChineseHybridId;
        }

        if (IsChineseChat(chat)
            && (think is null || IsChineseThink(think) || IsOpenAiThink(think))
            && (fast is null || IsOpenAiFast(fast)))
        {
            return DevDualId;
        }

        if (IsOpenAiChat(chat)
            && (think is null || IsOpenAiThink(think) || IsChineseThink(think))
            && (fast is null || IsOpenAiFast(fast)))
        {
            return OpenAiCostId;
        }

        return CustomId;
    }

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

    private static string CanonicalizeModelId(string rawModel)
        => KnownModels.Find(rawModel.Trim())?.Id.Value ?? rawModel.Trim();

    private static bool IsChineseChat(string id)
        => id.Equals(KnownModels.FoundryDeepSeekV41Flash.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryDeepSeekV32.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals("deepseek/deepseek-v4.1-flash", StringComparison.OrdinalIgnoreCase);

    private static bool IsChineseThink(string id)
        => id.Equals(KnownModels.FoundryKimiK31Pro.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryDeepSeekR1.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryDeepSeekV4Pro.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals("moonshotai/kimi-k3.1-pro", StringComparison.OrdinalIgnoreCase)
            || id.Equals("z-ai/glm-5.3", StringComparison.OrdinalIgnoreCase);

    private static bool IsChineseFast(string id)
        => id.Equals(KnownModels.FoundryDeepSeekV32.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryDeepSeekV41Flash.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals("z-ai/glm-5.3-flash", StringComparison.OrdinalIgnoreCase)
            || id.Equals("minimax/minimax-m3.1-flash", StringComparison.OrdinalIgnoreCase);

    private static bool IsOpenAiChat(string id)
        => id.Equals("gpt-5.4-mini", StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryGpt54Mini.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals("gpt-5.4", StringComparison.OrdinalIgnoreCase);

    private static bool IsOpenAiThink(string id)
        => id.Equals("gpt-5.6-luna", StringComparison.OrdinalIgnoreCase)
            || id.Equals("gpt-5.6-terra", StringComparison.OrdinalIgnoreCase)
            || id.Equals("gpt-5.6-sol", StringComparison.OrdinalIgnoreCase);

    private static bool IsOpenAiFast(string id)
        => id.Equals("gpt-5.4-nano", StringComparison.OrdinalIgnoreCase)
            || id.Equals("gpt-5.4-mini", StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryGpt54Mini.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryGpt4oMini.Id.Value, StringComparison.OrdinalIgnoreCase);
}
