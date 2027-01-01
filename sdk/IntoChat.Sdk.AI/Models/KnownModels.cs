using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace IntoChat.Sdk.AI.Models;

public static class KnownModels
{
    private static readonly ModelPrice FreePrice = new(0m, 0m, 0m, 0m);

    public static readonly ModelCard CloudProDefault = new(new("intochat-cloud-pro"), AiProvider.Host, "IntoChat Cloud Pro", "IntoChat Cloud Pro", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning, ModelRole.Medium);
    public static readonly ModelCard DeepSeekV4Flash = new(new("deepseek-v4-flash"), AiProvider.Host, "DeepSeek V4", "DeepSeek V4 Flash (284B MoE NVFP4)", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard, FreePrice, 168_310_000_000L, 131_072) { LicenseSpdx = "MIT" };
    public static readonly ModelCard DeepSeekV41Flash = new(new("deepseek/deepseek-v4.1-flash"), AiProvider.OpenRouter, "DeepSeek V4", "DeepSeek V4.1 Flash", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools, ModelRole.Medium);
    public static readonly ModelCard Gemma412B = new(new("gemma4:12b"), AiProvider.Ollama, "Gemma 4", "Gemma 4 12B", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision, ModelRole.Hard, FreePrice, 8_100_000_000L, 131_072);
    public static readonly ModelCard Gemma4 = new(new("gemma4:e2b"), AiProvider.Ollama, "Gemma 4", "Gemma 4 E2B", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision, ModelRole.Light, FreePrice, 5_200_000_000L);
    public static readonly ModelCard Gemma4E4BIt = new(new("gemma-4-e4b-it"), AiProvider.LlamaCpp, "Gemma 4", "Gemma 4 E4B", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Hear, ModelRole.Medium, FreePrice, 3_328_599_654L, 131_072);
    public static readonly ModelCard Gemma426BA4B = new(new("gemma-4-26b-a4b"), AiProvider.LlamaCpp, "Gemma 4", "Gemma 4 26B-A4B", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning, ModelRole.Vision, FreePrice, 16_965_120_819L, 131_072);
    public static readonly ModelCard Gemma431BIt = new(new("gemma-4-31b-it"), AiProvider.LlamaCpp, "Gemma 4", "Gemma 4 31B", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning, ModelRole.Hard, FreePrice, 20_293_720_473L, 131_072);
    public static readonly ModelCard Qwen317B = new(new("qwen3-1.7b"), AiProvider.LlamaCpp, "Qwen 3", "Qwen 3 1.7B", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning | ModelAbilities.Talk, ModelRole.Light, FreePrice, 1_202_590_842L, 32_768);
    public static readonly ModelCard Qwen35 = new(new("qwen3.5:4b"), AiProvider.Ollama, "Qwen 3.5", "Qwen 3.5 4B", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision, ModelRole.Light, FreePrice, 3_400_000_000L);
    public static readonly ModelCard Qwen38B = new(new("qwen3:8b"), AiProvider.Ollama, "Qwen 3", "Qwen 3 8B", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Medium, FreePrice, 5_200_000_000L, 32_768);
    public static readonly ModelCard Qwen314B = new(new("qwen3:14b"), AiProvider.Ollama, "Qwen 3", "Qwen 3 14B", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard, FreePrice, 9_000_000_000L, 32_768);
    public static readonly ModelCard Qwen330BA3B = new(new("qwen3-30b-a3b"), AiProvider.LlamaCpp, "Qwen 3", "Qwen 3 30B-A3B", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard, FreePrice, 19_112_604_467L, 131_072);
    public static readonly ModelCard Qwen25Coder14B = new(new("qwen2.5-coder:14b"), AiProvider.Ollama, "Qwen 2.5 Coder", "Qwen 2.5 Coder 14B", Where.Device, ModelAbilities.Text | ModelAbilities.Tools, ModelRole.Hard, FreePrice, 9_000_000_000L, 32_768);
    public static readonly ModelCard Qwen3Abliterated14B = new(new("huihui_ai/qwen3-abliterated:14b"), AiProvider.Ollama, "Qwen 3 Abliterated", "Qwen 3 14B Abliterated (Ollama, Native Tools + Reasoning)", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard, FreePrice, 9_001_748_832L, 32_768) { IsUncensored = true };
    public static readonly ModelCard Phi4Mini = new(new("phi-4-mini"), AiProvider.FoundryLocal, "Phi 4", "Phi-4-mini (NPU)", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Talk, ModelRole.Light, FreePrice, 2_576_980_377L, 131_072) { LicenseSpdx = "MIT" };
    public static readonly ModelCard Lfm3Vl2B = new(new("lfm3-vl-2b"), AiProvider.LlamaCpp, "LFM 3", "LFM 3 VL 2B", Where.Device, ModelAbilities.Text | ModelAbilities.Vision, ModelRole.Vision, FreePrice, 1_556_925_644L, 32_768) { LicenseSpdx = "LFM-1.0" };
    public static readonly ModelCard TextEmbedding3Small = new(new("text-embedding-3-small"), AiProvider.OpenAI, "Text Embedding 3", "Text Embedding 3 Small", Where.Cloud, ModelAbilities.Embed, ModelRole.Embed, new(0.02m, 0m, 0.02m, 0m));
    public static readonly ModelCard SnowflakeArcticEmbedMv2 = new(new("snowflake-arctic-embed-m-v2"), AiProvider.SherpaOnnx, "Snowflake Arctic Embed", "Snowflake Arctic Embed m v2.0 (256-D MRL)", Where.Device, ModelAbilities.Embed, ModelRole.Embed, FreePrice, 81_788_928L, 8_192) { LicenseSpdx = "Apache-2.0", Zone = DistributionZone.Bundled };
    public static readonly ModelCard Qwen3Embedding06B = new(new("qwen3-embedding-0.6b"), AiProvider.SherpaOnnx, "Qwen 3 Embedding", "Qwen 3 Embedding 0.6B (32K)", Where.Device, ModelAbilities.Embed, ModelRole.Embed, FreePrice, 398_458_880L, 32_768) { LicenseSpdx = "Apache-2.0" };
    public static readonly ModelCard EmbeddingGemma = new(new("embeddinggemma"), AiProvider.Ollama, "EmbeddingGemma", "EmbeddingGemma", Where.Device, ModelAbilities.Embed, ModelRole.Embed, FreePrice, 622_000_000L) { LicenseSpdx = "Gemma-Terms", Zone = DistributionZone.CommunityOptIn };
    public static readonly ModelCard SileroVadV5 = new(new("silero-vad-v5"), AiProvider.SherpaOnnx, "Silero VAD", "Silero VAD v5", Where.Device, ModelAbilities.Hear, ModelRole.Hear, FreePrice, 2_327_524L) { LicenseSpdx = "MIT", Zone = DistributionZone.Bundled };
    public static readonly ModelCard MoonshineTiny = new(new("moonshine-tiny"), AiProvider.SherpaOnnx, "Moonshine", "Moonshine Tiny (CPU ONNX)", Where.Device, ModelAbilities.Hear, ModelRole.Hear, FreePrice, 36_700_160L) { LicenseSpdx = "MIT", Zone = DistributionZone.Bundled };
    public static readonly ModelCard MoonshineBase = new(new("moonshine-base"), AiProvider.SherpaOnnx, "Moonshine", "Moonshine Base (CPU ONNX)", Where.Device, ModelAbilities.Hear, ModelRole.Hear, FreePrice, 125_829_120L) { LicenseSpdx = "MIT" };
    public static readonly ModelCard ParakeetTdt06Bv3 = new(new("parakeet-tdt-0.6b-v3"), AiProvider.SherpaOnnx, "Parakeet TDT", "Parakeet TDT 0.6B v3 (25 Languages)", Where.Device, ModelAbilities.Hear, ModelRole.Hear, FreePrice, 671_088_640L) { LicenseSpdx = "CC-BY-4.0" };
    public static readonly ModelCard PiperVitsEn = new(new("piper-vits-en"), AiProvider.SherpaOnnx, "Piper VITS", "Piper VITS English (CPU ONNX)", Where.Device, ModelAbilities.Speak, ModelRole.Speak, FreePrice, 29_360_128L) { LicenseSpdx = "MIT", Zone = DistributionZone.Bundled };
    public static readonly ModelCard Caramel2 = new(new("caramel-2"), AiProvider.SherpaOnnx, "Caramel 2", "Caramel 2 (48 kHz MLX)", Where.Device, ModelAbilities.Speak, ModelRole.Speak, FreePrice, 2_576_980_377L) { LicenseSpdx = "Apache-2.0" };
    public static readonly ModelCard Gpt4oMiniTranscribe = new(new("gpt-4o-mini-transcribe"), AiProvider.OpenAI, "GPT-4o Transcribe", "GPT-4o Mini Transcribe", Where.Cloud, ModelAbilities.Hear, ModelRole.Hear);
    public static readonly ModelCard Gpt4oTranscribe = new(new("gpt-4o-transcribe"), AiProvider.OpenAI, "GPT-4o Transcribe", "GPT-4o Transcribe", Where.Cloud, ModelAbilities.Hear, ModelRole.Hear);
    public static readonly ModelCard WhisperLargeV3Turbo = new(new("whisper-large-v3-turbo"), AiProvider.FoundryLocal, "Whisper", "Whisper Large V3 Turbo", Where.Device, ModelAbilities.Hear, ModelRole.Hear) { LicenseSpdx = "MIT" };
    public static readonly ModelCard WhisperSmall = new(new("whisper-small"), AiProvider.FoundryLocal, "Whisper", "Whisper Small", Where.Device, ModelAbilities.Hear, ModelRole.Hear) { LicenseSpdx = "MIT" };
    public static readonly ModelCard WhisperTiny = new(new("whisper-tiny"), AiProvider.FoundryLocal, "Whisper", "Whisper Tiny", Where.Device, ModelAbilities.Hear, ModelRole.Hear) { LicenseSpdx = "MIT" };
    public static readonly ModelCard Kokoro82M = new(new("kokoro-82m"), AiProvider.SherpaOnnx, "Kokoro", "Kokoro 82M", Where.Device, ModelAbilities.Speak, ModelRole.Speak, FreePrice, 96_468_992L) { LicenseSpdx = "Apache-2.0" };
    public static readonly ModelCard Supertonic3 = new(new("supertonic-3"), AiProvider.SherpaOnnx, "Supertonic 3", "Supertonic 3 Multilingual (31 Languages)", Where.Device, ModelAbilities.Speak, ModelRole.Speak, FreePrice, 131_087_419L) { LicenseSpdx = "OpenRAIL-M" };
    public static readonly ModelCard Gpt4oMiniTts = new(new("gpt-4o-mini-tts"), AiProvider.OpenAI, "GPT-4o TTS", "GPT-4o Mini TTS", Where.Cloud, ModelAbilities.Speak, ModelRole.Speak, new(0.6m, 12.0m, 0.6m, 0m));
    public static readonly ModelCard Jev = new(new("jev-latest"), AiProvider.TypeSafe, "Jev", "Jev", Where.Cloud, ModelAbilities.Text, ModelRole.Light);
    public static readonly ModelCard LocalJev = new(new("llama3.1"), AiProvider.Ollama, "Llama 3.1", "Local Jev (Llama 3.1)", Where.Device, ModelAbilities.Text, ModelRole.Light);
    public static readonly ModelCard Qwen435BA3BUncensored = new(new("qwen4-35b-a3b-uncensored"), AiProvider.LlamaCpp, "Qwen 4 Uncensored", "Qwen 4 35B-A3B Uncensored (On-Device GGUF)", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning, ModelRole.Hard, FreePrice, 36_329_503_168L, 32_768) { IsUncensored = true };
    public static readonly ModelCard Qwen25Coder14BUncensored = new(new("qwen2.5-coder-14b-uncensored"), AiProvider.LlamaCpp, "Qwen 2.5 Coder Uncensored", "Qwen 2.5 Coder 14B Uncensored (On-Device GGUF, 16GB VRAM)", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard, FreePrice, 8_988_110_720L, 32_768) { IsUncensored = true };
    public static readonly ModelCard MiniCpm515BA25BUncensored = new(new("minicpm5-15b-a2.5b-uncensored"), AiProvider.LlamaCpp, "MiniCPM 5 Uncensored", "MiniCPM 5 15B-A2.5B Uncensored (On-Device GGUF, 16GB VRAM)", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard, FreePrice, 9_301_334_272L, 32_768) { IsUncensored = true };
    public static readonly ModelCard Lfm317B = new(new("lfm3-1.7b"), AiProvider.LlamaCpp, "LFM 3", "LFM 3 1.7B (LiquidAI GGUF)", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Talk, ModelRole.Light, FreePrice, 1_050_000_000L, 32_768) { LicenseSpdx = "LFM-1.0" };
    public static readonly ModelCard Lfm317BQ8 = new(new("lfm3-1.7b-q8"), AiProvider.LlamaCpp, "LFM 3", "LFM 3 1.7B Q8_0 (LiquidAI GGUF)", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Talk, ModelRole.Light, FreePrice, 1_932_735_283L, 32_768) { LicenseSpdx = "LFM-1.0" };
    public static readonly ModelCard Lfm317BUncensored = new(new("lfm3-1.7b-uncensored"), AiProvider.LlamaCpp, "LFM 3 Uncensored", "LFM 3 1.7B Uncensored (On-Device GGUF)", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning | ModelAbilities.Talk, ModelRole.Light, FreePrice, 1_132_208_000L, 32_768) { LicenseSpdx = "LFM-1.0", IsUncensored = true };
    public static readonly ModelCard MuseGlimmer15 = new(new("muse-glimmer-1.5"), AiProvider.LlamaCpp, "Muse Glimmer 1.5", "Muse Glimmer 1.5 30B (1M Context, Multimodal, Apache 2.0)", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning, ModelRole.Hard, FreePrice, 17_000_000_000L, 1_048_576);
    public static readonly ModelCard MuseGlimmer15Uncensored = new(new("muse-glimmer-1.5-uncensored"), AiProvider.LlamaCpp, "Muse Glimmer 1.5 Uncensored", "Muse Glimmer 1.5 30B Uncensored (1M Context, Multimodal)", Where.Device, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning, ModelRole.Hard, FreePrice, 16_935_316_192L, 1_048_576) { IsUncensored = true, LicenseSpdx = "Apache-2.0" };
    public static readonly ModelCard FoundryDeepSeekV41Flash = new(new("foundry/DeepSeek-V4.1-Flash"), AiProvider.AzureFoundry, "DeepSeek V4", "DeepSeek V4.1 Flash (Azure AI Foundry)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools, ModelRole.Medium);
    public static readonly ModelCard FoundryDeepSeekV32 = new(new("DeepSeek-V3.2"), AiProvider.AzureFoundry, "DeepSeek V3", "DeepSeek-V3.2 (Azure AI Foundry)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools, ModelRole.Light);
    public static readonly ModelCard FoundryDeepSeekR1 = new(new("DeepSeek-R1"), AiProvider.AzureFoundry, "DeepSeek R1", "DeepSeek-R1 (Azure AI Foundry)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard);
    public static readonly ModelCard FoundryDeepSeekV4Pro = new(new("foundry/DeepSeek-V4-Pro"), AiProvider.AzureFoundry, "DeepSeek V4", "DeepSeek V4 Pro (Azure AI Foundry)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard);
    public static readonly ModelCard FoundryKimiK31Pro = new(new("foundry/Kimi-K3.1-Pro"), AiProvider.AzureFoundry, "Kimi K3.1", "Kimi K3.1 Pro (Azure AI Foundry)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning, ModelRole.Hard);
    public static readonly ModelCard FoundryGpt54Mini = new(new("foundry/gpt-5.4-mini"), AiProvider.AzureFoundry, "GPT-5.4", "GPT-5.4 Mini (Azure AI Foundry)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision, ModelRole.Light);
    public static readonly ModelCard FoundryO4Mini = new(new("foundry/o4-mini"), AiProvider.AzureFoundry, "o4", "o4-mini (Azure AI Foundry)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning, ModelRole.Hard);
    public static readonly ModelCard FoundryGpt4oMini = new(new("foundry/gpt-4o-mini"), AiProvider.AzureFoundry, "GPT-4o", "GPT-4o Mini (Azure AI Foundry)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision, ModelRole.Light);
    public static readonly ModelCard FoundryGpt4oMiniTranscribe = new(new("foundry/gpt-4o-mini-transcribe"), AiProvider.AzureFoundry, "GPT-4o Transcribe", "GPT-4o Mini Transcribe (Azure AI Foundry)", Where.Cloud, ModelAbilities.Hear, ModelRole.Hear);
    public static readonly ModelCard FoundryGpt4oTranscribe = new(new("foundry/gpt-4o-transcribe"), AiProvider.AzureFoundry, "GPT-4o Transcribe", "GPT-4o Transcribe (Azure AI Foundry)", Where.Cloud, ModelAbilities.Hear, ModelRole.Hear);
    public static readonly ModelCard FoundryGpt4oMiniTts = new(new("foundry/gpt-4o-mini-tts"), AiProvider.AzureFoundry, "GPT-4o TTS", "GPT-4o Mini TTS (Azure AI Foundry)", Where.Cloud, ModelAbilities.Speak, ModelRole.Speak);
    public static readonly ModelCard FoundryGptRealtime = new(new("foundry/gpt-realtime"), AiProvider.AzureFoundry, "GPT Realtime", "GPT Realtime (Azure AI Foundry)", Where.Cloud, ModelAbilities.Talk, ModelRole.Talk);
    public static readonly ModelCard FoundryTextEmbedding3Small = new(new("foundry/text-embedding-3-small"), AiProvider.AzureFoundry, "Text Embedding 3", "Text Embedding 3 Small (Azure AI Foundry)", Where.Cloud, ModelAbilities.Embed, ModelRole.Embed);
    public static readonly ModelCard FoundryGptImage1 = new(new("foundry/gpt-image-1"), AiProvider.AzureFoundry, "GPT Image", "GPT Image 1 (Azure AI Foundry)", Where.Cloud, ModelAbilities.Vision | ModelAbilities.Image, ModelRole.Vision);
    public static readonly ModelCard GeminiNeon = new(new("gemini-4-neon-low"), AiProvider.Antigravity, "Antigravity", "Gemini Neon", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard);
    public static readonly ModelCard GeminiCarbon = new(new("gemini-4-carbon-low"), AiProvider.Antigravity, "Antigravity", "Gemini Carbon", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard);
    public static readonly ModelCard GeminiHelium = new(new("gemini-helium-low"), AiProvider.Antigravity, "Antigravity", "Gemini Helium", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Medium);
    public static readonly ModelCard ClaudeCliSonnet = new(new("claude-sonnet-4-6"), AiProvider.ClaudeCli, "Claude Code CLI", "Claude Sonnet 4.6 (CLI)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Medium);
    public static readonly ModelCard ClaudeCliOpus = new(new("claude-opus-4-6"), AiProvider.ClaudeCli, "Claude Code CLI", "Claude Opus 4.6 (CLI)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard);
    public static readonly ModelCard CodexCliGpt54 = new(new("gpt-5.4"), AiProvider.CodexCli, "Codex CLI", "GPT-5.4 (Codex CLI)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard);
    public static readonly ModelCard CodexCliO4Mini = new(new("o4-mini-codex"), AiProvider.CodexCli, "Codex CLI", "o4-mini (Codex CLI)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Medium);
    public static readonly ModelCard GeminiCliPro = new(new("gemini-2.5-pro"), AiProvider.GeminiCli, "Gemini CLI", "Gemini 2.5 Pro (CLI)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Hard);
    public static readonly ModelCard GeminiCliFlash = new(new("gemini-2.5-flash"), AiProvider.GeminiCli, "Gemini CLI", "Gemini 2.5 Flash (CLI)", Where.Cloud, ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning, ModelRole.Medium);

    private static readonly ConcurrentDictionary<string, ModelCard> Registry = BuildInitialRegistry();

    public static IReadOnlyList<ModelCard> All => Registry.Values.Distinct().ToArray();

    public static RoleMap Defaults { get; } = new(
        ImmutableDictionary<ModelRole, ModelId>.Empty
            .Add(ModelRole.Light, Lfm317BUncensored.Id)
            .Add(ModelRole.Medium, Qwen38B.Id)
            .Add(ModelRole.Hard, Qwen3Abliterated14B.Id)
            .Add(ModelRole.Vision, Gemma412B.Id)
            .Add(ModelRole.Hear, WhisperLargeV3Turbo.Id)
            .Add(ModelRole.Speak, Kokoro82M.Id)
            .Add(ModelRole.Talk, Lfm317BUncensored.Id)
            .Add(ModelRole.Embed, SnowflakeArcticEmbedMv2.Id),
        ImmutableDictionary<ModelRole, ModelId>.Empty
            .Add(ModelRole.Light, FoundryDeepSeekV32.Id)
            .Add(ModelRole.Medium, FoundryDeepSeekV41Flash.Id)
            .Add(ModelRole.Hard, FoundryKimiK31Pro.Id)
            .Add(ModelRole.Vision, FoundryGptImage1.Id)
            .Add(ModelRole.Hear, FoundryGpt4oMiniTranscribe.Id)
            .Add(ModelRole.Speak, FoundryGpt4oMiniTts.Id)
            .Add(ModelRole.Talk, FoundryGptRealtime.Id)
            .Add(ModelRole.Embed, FoundryTextEmbedding3Small.Id));

    public static void Register(ModelCard card, params string[] aliases)
    {
        ArgumentNullException.ThrowIfNull(card);
        Registry[card.Id.Value] = card;
        foreach (var alias in aliases)
        {
            var trimmed = alias?.Trim();
            if (!string.IsNullOrEmpty(trimmed)) { Registry[trimmed] = card; }
        }
    }

    public static ModelCard? Find(string? idOrAlias)
    {
        if (string.IsNullOrWhiteSpace(idOrAlias)) { return null; }
        var key = idOrAlias.Trim();
        if (key.StartsWith("preset:", StringComparison.OrdinalIgnoreCase))
        {
            key = key["preset:".Length..].Trim();
            if (key.Length == 0) { return null; }
        }
        return Registry.TryGetValue(key, out var card) ? card : null;
    }

    private static ConcurrentDictionary<string, ModelCard> BuildInitialRegistry()
    {
        var map = new ConcurrentDictionary<string, ModelCard>(StringComparer.OrdinalIgnoreCase);
        void Add(ModelCard c, params string[] aliases)
        {
            map[c.Id.Value] = c;
            foreach (var a in aliases) { map[a] = c; }
        }

        Add(CloudProDefault, "intochat-cloud", "cloud-pro");
        Add(DeepSeekV4Flash, "nvidia/DeepSeek-V4-Flash-NVFP4", "deepseek-v4-flash-nvfp4");
        Add(DeepSeekV41Flash, "IDeepSeekV41Flash", "DeepSeekV41Flash", "deepseekv41flash");
        Add(Gemma412B, "IGemma412B", "Gemma412B", "gemma4-12b");
        Add(Gemma4, "IGemma4", "Gemma4", "gemma4");
        Add(Gemma4E4BIt, "gemma4-e4b", "google/gemma-4-E4B-it");
        Add(Gemma426BA4B, "gemma4-26b");
        Add(Gemma431BIt, "gemma4-31b");
        Add(Qwen317B, "Qwen/Qwen3-1.7B");
        Add(Qwen35, "IQwen35", "Qwen35", "qwen35");
        Add(Qwen38B, "qwen3-8b", "Qwen/Qwen3-8B");
        Add(Qwen314B, "qwen3-14b", "Qwen/Qwen3-14B");
        Add(Qwen330BA3B, "Qwen/Qwen3-30B-A3B");
        Add(Qwen25Coder14B, "qwen2.5-coder");
        Add(Qwen3Abliterated14B, "qwen3-abliterated:14b", "qwen3-abliterated", "huihui_ai/qwen3-abliterated");
        Add(Phi4Mini, "microsoft/Phi-4-mini");
        Add(Lfm3Vl2B, "LiquidAI/LFM3-VL-2B");
        Add(TextEmbedding3Small, "ITextEmbedding3Small", "TextEmbedding3Small");
        Add(SnowflakeArcticEmbedMv2, "arctic-embed", "Snowflake/snowflake-arctic-embed-m-v2.0");
        Add(Qwen3Embedding06B, "Qwen/Qwen3-Embedding-0.6B");
        Add(EmbeddingGemma, "IEmbeddingGemma", "EmbeddingGemma");
        Add(SileroVadV5, "silero-vad");
        Add(MoonshineTiny, "moonshine-tiny-onnx");
        Add(MoonshineBase, "moonshine-base-onnx");
        Add(ParakeetTdt06Bv3, "parakeet-tdt");
        Add(PiperVitsEn, "piper-vits");
        Add(Caramel2, "caramel-2-48khz");
        Add(Lfm317BQ8, "lfm3-q8");
        Add(Gpt4oMiniTranscribe, "IGpt4oMiniTranscribe", "Gpt4oMiniTranscribe");
        Add(Gpt4oTranscribe, "IGpt4oTranscribe", "Gpt4oTranscribe");
        Add(WhisperLargeV3Turbo, "IWhisperLargeV3Turbo", "WhisperLargeV3Turbo");
        Add(WhisperSmall, "IWhisperSmall", "WhisperSmall");
        Add(WhisperTiny, "IWhisperTiny", "WhisperTiny");
        Add(Kokoro82M, "kokoro");
        Add(Supertonic3, "supertonic", "supertonic3", "supertonic-3-multilingual");
        Add(Gpt4oMiniTts, "IGpt4oMiniTts", "Gpt4oMiniTts");
        Add(Jev, "IJev", "Jev");
        Add(LocalJev, "ILocalJev", "LocalJev");
        Add(Qwen435BA3BUncensored, "qwen4-uncensored", "qwen4-35b-uncensored", "AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF");
        Add(Qwen25Coder14BUncensored, "qwen-coder-14b-uncensored", "qwen25-coder-14b-uncensored", "roleplaiapp/Qwen2.5-Coder-14B-Instruct-Uncensored-Q4_K_M-GGUF");
        Add(MiniCpm515BA25BUncensored, "minicpm5-uncensored", "AtomicChat/MiniCPM5-15B-A2.5B-Uncensored-GGUF");
        Add(Lfm317B, "lfm3", "LiquidAI/LFM3-1.7B");
        Add(Lfm317BUncensored, "lfm3-uncensored", "AtomicChat/LFM3-1.7B-Uncensored-GGUF");
        Add(MuseGlimmer15, "meta-models/Muse-Glimmer-1.5-30B", "muse-glimmer-1.5-30b", "MuseGlimmer15");
        Add(MuseGlimmer15Uncensored, "AtomicChat/Muse-Glimmer-1.5-30B-Uncensored-GGUF", "muse-glimmer-uncensored", "muse-uncensored");
        Add(FoundryDeepSeekV41Flash, "FoundryDeepSeekV41Flash");
        Add(FoundryDeepSeekV32, "FoundryDeepSeekV32", "foundry/DeepSeek-V3.2", "deepseek-v3.2");
        Add(FoundryDeepSeekR1, "FoundryDeepSeekR1", "foundry/DeepSeek-R1", "deepseek-r1");
        Add(FoundryDeepSeekV4Pro, "FoundryDeepSeekV4Pro");
        Add(FoundryKimiK31Pro, "FoundryKimiK31Pro");
        Add(FoundryGpt54Mini, "FoundryGpt54Mini");
        Add(FoundryO4Mini, "FoundryO4Mini");
        Add(FoundryGpt4oMini, "FoundryGpt4oMini");
        Add(FoundryGpt4oMiniTranscribe, "FoundryGpt4oMiniTranscribe");
        Add(FoundryGpt4oTranscribe, "FoundryGpt4oTranscribe");
        Add(FoundryGpt4oMiniTts, "FoundryGpt4oMiniTts");
        Add(FoundryGptRealtime, "FoundryGptRealtime");
        Add(FoundryTextEmbedding3Small, "FoundryTextEmbedding3Small");
        Add(FoundryGptImage1, "FoundryGptImage1");
        Add(GeminiNeon, "neon", "antigravity/neon");
        Add(GeminiCarbon, "carbon", "antigravity/carbon");
        Add(GeminiHelium, "helium", "antigravity/helium");
        Add(ClaudeCliSonnet, "claude-cli/sonnet", "claude-cli");
        Add(ClaudeCliOpus, "claude-cli/opus");
        Add(CodexCliGpt54, "codex-cli", "codex-cli/gpt-5.4");
        Add(CodexCliO4Mini, "codex-cli/o4-mini");
        Add(GeminiCliPro, "gemini-cli", "gemini-cli/pro");
        Add(GeminiCliFlash, "gemini-cli/flash");
        return map;
    }
}
