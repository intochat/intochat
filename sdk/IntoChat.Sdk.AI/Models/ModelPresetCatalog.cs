using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
namespace IntoChat.Sdk.AI.Models;

public sealed record FoundryDeploymentSpec(
    string DeploymentName,
    string Format,
    string ModelName,
    string? Version,
    string SkuName = "GlobalStandard",
    int Capacity = 50);

public sealed partial record ModelPreset(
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

    public static ModelPreset ChineseHybridDefault { get; } = new(
        Id: ChineseHybridId,
        DisplayName: "Chinese + OpenAI Voice (Default)",
        PrimaryProvider: AiProvider.AzureFoundry,
        Roles: new Dictionary<ModelRole, ModelId>
        {
            [ModelRole.Medium] = KnownModels.FoundryDeepSeekV41Flash.Id,
            [ModelRole.Hard] = KnownModels.FoundryKimiK31Pro.Id,
            [ModelRole.Light] = KnownModels.FoundryDeepSeekV32.Id,
            [ModelRole.Hear] = KnownModels.FoundryGpt4oMiniTranscribe.Id,
            [ModelRole.Speak] = KnownModels.FoundryGpt4oMiniTts.Id,
            [ModelRole.Talk] = KnownModels.FoundryGptRealtime.Id,
            [ModelRole.Embed] = KnownModels.FoundryTextEmbedding3Small.Id,
            [ModelRole.Vision] = KnownModels.FoundryGptImage1.Id,
        },
        RequiredFoundryDeployments:
        [
            new("DeepSeek-V4.1-Flash", "DeepSeek", "DeepSeek-V4.1-Flash", "2026-09-10", "GlobalStandard", 20),
            new("DeepSeek-V3.2", "DeepSeek", "DeepSeek-V3.2", "1", "GlobalStandard", 20),
            new("Kimi-K3.1-Pro", "MoonshotAI", "Kimi-K3.1-Pro", "2026-11-04", "GlobalStandard", 30),
            new("gpt-5.4-mini", "OpenAI", "gpt-5.4-mini", "2026-03-17", "DataZoneStandard", 50),
            new("gpt-4o-mini-transcribe", "OpenAI", "gpt-4o-mini-transcribe", "2025-12-15", "GlobalStandard", 50),
            new("gpt-4o-transcribe", "OpenAI", "gpt-4o-transcribe", "2025-03-20", "GlobalStandard", 50),
            new("gpt-4o-mini-tts", "OpenAI", "tts", "001", "Standard", 3),
            new("gpt-realtime", "OpenAI", "gpt-realtime-mini", "2025-12-15", "GlobalStandard", 20),
            new("text-embedding-3-small", "OpenAI", "text-embedding-3-small", "1", "GlobalStandard", 100),
            new("gpt-image-1", "OpenAI", "gpt-image-1", "2025-04-15", "GlobalStandard", 10),
        ]);

    public static ModelPreset AzureFoundryDefault => ChineseHybridDefault;

    public static ModelPreset DevDual { get; } = ChineseHybridDefault with
    {
        Id = DevDualId,
        DisplayName = "Dev Dual Stack",
        Roles = new Dictionary<ModelRole, ModelId>(ChineseHybridDefault.Roles)
        {
            [ModelRole.Medium] = KnownModels.FoundryDeepSeekV41Flash.Id,
            [ModelRole.Hard] = KnownModels.FoundryKimiK31Pro.Id,
            [ModelRole.Light] = KnownModels.FoundryGpt54Mini.Id,
        },
    };

    public static ModelPreset OpenAiCost { get; } = ChineseHybridDefault with
    {
        Id = OpenAiCostId,
        DisplayName = "OpenAI Cost-Effective",
        Roles = new Dictionary<ModelRole, ModelId>(ChineseHybridDefault.Roles)
        {
            [ModelRole.Medium] = KnownModels.FoundryGpt54Mini.Id,
            [ModelRole.Hard] = KnownModels.FoundryKimiK31Pro.Id,
            [ModelRole.Light] = KnownModels.FoundryGpt54Mini.Id,
        },
    };

    public static ModelPreset AzureFoundryEconomy => DevDual;

    public static ModelPreset LocalSelfHosted { get; } = new(
        Id: LocalSelfHostedId,
        DisplayName: "Local Device Stack (Tiered LFM3 1.7B + Qwen 3 8B/14B + Sherpa/Whisper)",
        PrimaryProvider: AiProvider.Ollama,
        Roles: new Dictionary<ModelRole, ModelId>
        {
            [ModelRole.Medium] = KnownModels.Qwen38B.Id,
            [ModelRole.Hard] = KnownModels.Qwen3Abliterated14B.Id,
            [ModelRole.Light] = KnownModels.Lfm317BUncensored.Id,
            [ModelRole.Vision] = KnownModels.Gemma412B.Id,
            [ModelRole.Embed] = KnownModels.SnowflakeArcticEmbedMv2.Id,
            [ModelRole.Hear] = KnownModels.WhisperLargeV3Turbo.Id,
            [ModelRole.Speak] = KnownModels.Kokoro82M.Id,
            [ModelRole.Talk] = KnownModels.Lfm317BUncensored.Id,
        },
        RequiredFoundryDeployments: []);

    public static IReadOnlyList<ModelPreset> All { get; } =
    [
        ChineseHybridDefault,
        DevDual,
        OpenAiCost,
        LocalSelfHosted,
    ];
}
