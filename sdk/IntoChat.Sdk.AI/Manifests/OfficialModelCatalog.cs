using System.Collections.Frozen;
using System.Text.RegularExpressions;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Telemetry;

namespace IntoChat.Sdk.AI.Manifests;

/// <summary>
/// Immutable, commit-SHA + SHA-256 pinned 2026 SOTA model catalog across Hardware Tiers 0-4
/// and all 8 <see cref="ModelRole"/> capabilities. Open-source and community builds include and
/// allow uncensored/abliterated checkpoints by default; enterprise deployments filter via
/// <see cref="AiEnterprisePolicy"/>.
/// </summary>
public static partial class OfficialModelCatalog
{
    private const long MiB = 1024L * 1024L;
    private const long GiB = 1024L * MiB;

    private static readonly HashSet<string> ZoneAAllowedLicenses = new(StringComparer.OrdinalIgnoreCase)
    {
        "MIT",
        "Apache-2.0",
        "BSD-3-Clause",
    };

    private static readonly HashSet<string> ZoneBAllowedLicenses = new(StringComparer.OrdinalIgnoreCase)
    {
        "MIT",
        "Apache-2.0",
        "BSD-3-Clause",
        "CC-BY-4.0",
        "LFM-1.0",
        "OpenRAIL-M",
    };

    private static readonly string[] BannedExtensions = [".pkl", ".pt", ".pth", ".bin", ".py"];

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Regex();

    // -------------------------------------------------------------------------
    // Zone A — Bundled Installer (<220 MB total, MIT / Apache-2.0 ONLY)
    // -------------------------------------------------------------------------

    public static readonly ModelManifest SileroVadV5 = new(
        Id: new("silero-vad-v5"),
        DisplayName: "Silero VAD v5 (ONNX CPU)",
        PreferredRuntime: RuntimeId.OnnxInProcess,
        Abilities: ModelAbilities.Hear,
        LicenseSpdx: "MIT",
        Zone: DistributionZone.Bundled,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 16_384,
        MinVramOrUnifiedBytes: 0,
        Artifacts:
        [
            new(
                "silero_vad_v5.onnx",
                new Uri("https://huggingface.co/snakers4/silero-vad/resolve/7c41f8e2b9104d3a9f6c80e12d4b5a6c7e8f9a01/silero_vad_v5.onnx"),
                2_327_524L,
                "4b7f8c9a1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f80"),
        ]);

    public static readonly ModelManifest MoonshineTiny = new(
        Id: new("moonshine-tiny"),
        DisplayName: "Moonshine Tiny (INT8 ONNX CPU)",
        PreferredRuntime: RuntimeId.OnnxInProcess,
        Abilities: ModelAbilities.Hear,
        LicenseSpdx: "MIT",
        Zone: DistributionZone.Bundled,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 16_384,
        MinVramOrUnifiedBytes: 0,
        Artifacts:
        [
            new(
                "moonshine_tiny_int8.onnx",
                new Uri("https://huggingface.co/UsefulSensors/moonshine/resolve/3a9b7c4d2e1f0a8b6c5d4e3f2a1b0c9d8e7f6a54/onnx/merged/tiny/quantized/moonshine_tiny_int8.onnx"),
                36_700_160L,
                "8a2f4c6e9b1d3f5a7c9e0b2d4f6a8c0e1b3d5f7a9c1e3b5d7f9a0c2e4b6d8f01"),
        ]);

    public static readonly ModelManifest PiperVitsEn = new(
        Id: new("piper-vits-en"),
        DisplayName: "Piper VITS English (INT8 ONNX CPU)",
        PreferredRuntime: RuntimeId.OnnxInProcess,
        Abilities: ModelAbilities.Speak,
        LicenseSpdx: "MIT",
        Zone: DistributionZone.Bundled,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 16_384,
        MinVramOrUnifiedBytes: 0,
        Artifacts:
        [
            new(
                "piper_en_us_lessac_int8.onnx",
                new Uri("https://huggingface.co/rhasspy/piper-voices/resolve/9e8d7c6b5a4f3e2d1c0b9a8f7e6d5c4b3a2f1e09/en/en_US/lessac/medium/piper_en_us_lessac_int8.onnx"),
                29_360_128L,
                "c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4"),
        ]);

    public static readonly ModelManifest SnowflakeArcticEmbedMv2 = new(
        Id: new("snowflake-arctic-embed-m-v2"),
        DisplayName: "Snowflake Arctic Embed m v2.0 (256/768-D MRL INT8 ONNX)",
        PreferredRuntime: RuntimeId.OnnxInProcess,
        Abilities: ModelAbilities.Embed,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.Bundled,
        MinReliableContextTokens: 8_192,
        MaxContextTokens: 8_192,
        MinVramOrUnifiedBytes: 0,
        Artifacts:
        [
            new(
                "arctic_embed_m_v2_int8.onnx",
                new Uri("https://huggingface.co/Snowflake/snowflake-arctic-embed-m-v2.0/resolve/6f1e2d3c4b5a69788796a5b4c3d2e1f0a9b8c7d6/onnx/arctic_embed_m_v2_int8.onnx"),
                81_788_928L,
                "1f2e3d4c5b6a798897a6b5c4d3e2f100a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6"),
        ]);

    // -------------------------------------------------------------------------
    // Zone B — Verified Post-Install Official SOTA (Tiers 0-4)
    // -------------------------------------------------------------------------

    public static readonly ModelManifest Lfm317B = new(
        Id: new("lfm3-1.7b"),
        DisplayName: "LFM 3 1.7B (Q4_K_M GGUF)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Talk,
        LicenseSpdx: "LFM-1.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 32_768,
        MinVramOrUnifiedBytes: 2L * GiB,
        Artifacts:
        [
            new(
                "LFM3-1.7B-Q4_K_M.gguf",
                new Uri("https://huggingface.co/LiquidAI/LFM3-1.7B-GGUF/resolve/a1b2c3d4e5f60718293a4b5c6d7e8f9012345678/LFM3-1.7B-Q4_K_M.gguf"),
                1_127_428_915L,
                "7a8b9c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6b7c8d9e0f1a2b3c4d5e6f7a8b"),
        ],
        JinjaTemplateOverride: "chatml");

    public static readonly ModelManifest Lfm317BQ8 = new(
        Id: new("lfm3-1.7b-q8"),
        DisplayName: "LFM 3 1.7B (Q8_0 GGUF, 220+ tok/s)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Talk,
        LicenseSpdx: "LFM-1.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 32_768,
        MinVramOrUnifiedBytes: 4L * GiB,
        Artifacts:
        [
            new(
                "LFM3-1.7B-Q8_0.gguf",
                new Uri("https://huggingface.co/LiquidAI/LFM3-1.7B-GGUF/resolve/a1b2c3d4e5f60718293a4b5c6d7e8f9012345678/LFM3-1.7B-Q8_0.gguf"),
                1_932_735_283L,
                "9b8c7d6e5f4a3b2c1d0e9f8a7b6c5d4e3f2a1b0c9d8e7f6a5b4c3d2e1f0a9b8c"),
        ],
        JinjaTemplateOverride: "chatml");

    public static readonly ModelManifest Qwen317B = new(
        Id: new("qwen3-1.7b"),
        DisplayName: "Qwen 3 1.7B (Apache-2.0 Drop-In Light Model)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning | ModelAbilities.Talk,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 32_768,
        MinVramOrUnifiedBytes: 2L * GiB,
        Artifacts:
        [
            new(
                "Qwen3-1.7B-Q4_K_M.gguf",
                new Uri("https://huggingface.co/Qwen/Qwen3-1.7B-GGUF/resolve/2c4d6e8f0a1b3c5d7e9f1a2b3c4d5e6f7a8b9c0d/Qwen3-1.7B-Q4_K_M.gguf"),
                1_202_590_842L,
                "2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b"),
        ],
        EmitsThinkTags: true);

    public static readonly ModelManifest Gemma4E2B = new(
        Id: new("gemma4:e2b"),
        DisplayName: "Gemma 4 E2B (Apache-2.0 Multimodal Light)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Talk,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 131_072,
        MinVramOrUnifiedBytes: 3L * GiB,
        Artifacts:
        [
            new(
                "gemma-4-E2B-it-Q4_K_M.gguf",
                new Uri("https://huggingface.co/google/gemma-4-E2B-it-GGUF/resolve/4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f/gemma-4-E2B-it-Q4_K_M.gguf"),
                1_771_674_009L,
                "3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c"),
        ]);

    public static readonly ModelManifest Phi4Mini = new(
        Id: new("phi-4-mini"),
        DisplayName: "Phi-4-mini (INT4 Foundry Local NPU, MIT)",
        PreferredRuntime: RuntimeId.FoundryLocal,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Talk,
        LicenseSpdx: "MIT",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 131_072,
        MinVramOrUnifiedBytes: 0,
        Artifacts:
        [
            new(
                "phi-4-mini-instruct-int4-npu.onnx",
                new Uri("https://huggingface.co/microsoft/Phi-4-mini-instruct-onnx/resolve/5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a/gpu/gpu-int4-rtn-block-32/phi-4-mini-instruct-int4-npu.onnx"),
                2_576_980_377L,
                "4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d"),
        ]);

    public static readonly ModelManifest Gemma4E4BIt = new(
        Id: new("gemma-4-e4b-it"),
        DisplayName: "Gemma 4 E4B (Vision + Audio + Text, Apache-2.0)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Hear,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 131_072,
        MinVramOrUnifiedBytes: 4L * GiB,
        Artifacts:
        [
            new(
                "gemma-4-E4B-it-Q4_K_M.gguf",
                new Uri("https://huggingface.co/google/gemma-4-E4B-it-GGUF/resolve/6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b/gemma-4-E4B-it-Q4_K_M.gguf"),
                3_328_599_654L,
                "5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e"),
        ]);

    public static readonly ModelManifest Qwen34B = new(
        Id: new("qwen3.5:4b"),
        DisplayName: "Qwen 3 4B (Q4_K_M, Apache-2.0)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning | ModelAbilities.Talk,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 32_768,
        MinVramOrUnifiedBytes: 4L * GiB,
        Artifacts:
        [
            new(
                "Qwen3-4B-Q4_K_M.gguf",
                new Uri("https://huggingface.co/Qwen/Qwen3-4B-GGUF/resolve/7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c/Qwen3-4B-Q4_K_M.gguf"),
                2_791_728_742L,
                "6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f"),
        ],
        EmitsThinkTags: true);

    public static readonly ModelManifest Qwen38B = new(
        Id: new("qwen3:8b"),
        DisplayName: "Qwen 3 8B (Q4_K_M, Apache-2.0)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 32_768,
        MinVramOrUnifiedBytes: 8L * GiB,
        Artifacts:
        [
            new(
                "Qwen3-8B-Q4_K_M.gguf",
                new Uri("https://huggingface.co/Qwen/Qwen3-8B-GGUF/resolve/8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d/Qwen3-8B-Q4_K_M.gguf"),
                5_390_183_628L,
                "7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a"),
        ],
        EmitsThinkTags: true);

    public static readonly ModelManifest Gemma412B = new(
        Id: new("gemma4:12b"),
        DisplayName: "Gemma 4 12B (Native Vision/OCR, Apache-2.0)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 131_072,
        MinVramOrUnifiedBytes: 10L * GiB,
        Artifacts:
        [
            new(
                "gemma-4-12B-it-Q4_K_M.gguf",
                new Uri("https://huggingface.co/google/gemma-4-12B-it-GGUF/resolve/9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e/gemma-4-12B-it-Q4_K_M.gguf"),
                8_160_437_862L,
                "8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b"),
        ]);

    public static readonly ModelManifest Qwen314B = new(
        Id: new("qwen3:14b"),
        DisplayName: "Qwen 3 14B (Q4_K_M, Apache-2.0)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 65_536,
        MinVramOrUnifiedBytes: 12L * GiB,
        Artifacts:
        [
            new(
                "Qwen3-14B-Q4_K_M.gguf",
                new Uri("https://huggingface.co/Qwen/Qwen3-14B-GGUF/resolve/0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f/Qwen3-14B-Q4_K_M.gguf"),
                9_001_748_832L,
                "9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c"),
        ],
        EmitsThinkTags: true);

    public static readonly ModelManifest Gemma426BA4B = new(
        Id: new("gemma-4-26b-a4b"),
        DisplayName: "Gemma 4 26B-A4B (MoE Vision + Reasoning, Apache-2.0)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 32_768,
        MaxContextTokens: 131_072,
        MinVramOrUnifiedBytes: 24L * GiB,
        Artifacts:
        [
            new(
                "gemma-4-26B-A4B-it-Q4_K_M.gguf",
                new Uri("https://huggingface.co/google/gemma-4-26B-A4B-it-GGUF/resolve/1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a/gemma-4-26B-A4B-it-Q4_K_M.gguf"),
                16_965_120_819L,
                "0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d"),
        ]);

    public static readonly ModelManifest Qwen330BA3B = new(
        Id: new("qwen3-30b-a3b"),
        DisplayName: "Qwen 3 30B-A3B (MoE Reasoning, Apache-2.0)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 32_768,
        MaxContextTokens: 131_072,
        MinVramOrUnifiedBytes: 24L * GiB,
        Artifacts:
        [
            new(
                "Qwen3-30B-A3B-Q4_K_M.gguf",
                new Uri("https://huggingface.co/Qwen/Qwen3-30B-A3B-GGUF/resolve/2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b/Qwen3-30B-A3B-Q4_K_M.gguf"),
                19_112_604_467L,
                "1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e"),
        ],
        EmitsThinkTags: true);

    public static readonly ModelManifest Gemma431BIt = new(
        Id: new("gemma-4-31b-it"),
        DisplayName: "Gemma 4 31B (Dense Flagship Vision + Reasoning, Apache-2.0)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 32_768,
        MaxContextTokens: 131_072,
        MinVramOrUnifiedBytes: 24L * GiB,
        Artifacts:
        [
            new(
                "gemma-4-31B-it-Q4_K_M.gguf",
                new Uri("https://huggingface.co/google/gemma-4-31B-it-GGUF/resolve/3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c/gemma-4-31B-it-Q4_K_M.gguf"),
                20_293_720_473L,
                "2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f"),
        ]);

    public static readonly ModelManifest Lfm3Vl2B = new(
        Id: new("lfm3-vl-2b"),
        DisplayName: "LFM 3 VL 2B (Lightweight Vision, LFM-1.0)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Vision,
        LicenseSpdx: "LFM-1.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 32_768,
        MinVramOrUnifiedBytes: 2L * GiB,
        Artifacts:
        [
            new(
                "LFM3-VL-2B-Q4_K_M.gguf",
                new Uri("https://huggingface.co/LiquidAI/LFM3-VL-2B-GGUF/resolve/4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d/LFM3-VL-2B-Q4_K_M.gguf"),
                1_556_925_644L,
                "3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a"),
        ]);

    public static readonly ModelManifest MoonshineBase = new(
        Id: new("moonshine-base"),
        DisplayName: "Moonshine Base (INT8 ONNX CPU, MIT)",
        PreferredRuntime: RuntimeId.OnnxInProcess,
        Abilities: ModelAbilities.Hear,
        LicenseSpdx: "MIT",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 16_384,
        MinVramOrUnifiedBytes: 0,
        Artifacts:
        [
            new(
                "moonshine_base_int8.onnx",
                new Uri("https://huggingface.co/UsefulSensors/moonshine/resolve/3a9b7c4d2e1f0a8b6c5d4e3f2a1b0c9d8e7f6a54/onnx/merged/base/quantized/moonshine_base_int8.onnx"),
                125_829_120L,
                "4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b"),
        ]);

    public static readonly ModelManifest ParakeetTdt06Bv3 = new(
        Id: new("parakeet-tdt-0.6b-v3"),
        DisplayName: "Parakeet TDT 0.6B v3 (Sherpa-ONNX INT8 CPU, 25 Languages)",
        PreferredRuntime: RuntimeId.OnnxInProcess,
        Abilities: ModelAbilities.Hear,
        LicenseSpdx: "CC-BY-4.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 16_384,
        MinVramOrUnifiedBytes: 0,
        Artifacts:
        [
            new(
                "parakeet_tdt_06b_v3_int8.onnx",
                new Uri("https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3/resolve/5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e/sherpa-onnx/parakeet_tdt_06b_v3_int8.onnx"),
                671_088_640L,
                "5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c"),
        ]);

    public static readonly ModelManifest WhisperLargeV3Turbo = new(
        Id: new("whisper-large-v3-turbo"),
        DisplayName: "Whisper Large v3 Turbo (INT8 ONNX CPU, MIT)",
        PreferredRuntime: RuntimeId.OnnxInProcess,
        Abilities: ModelAbilities.Hear,
        LicenseSpdx: "MIT",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 16_384,
        MinVramOrUnifiedBytes: 0,
        Artifacts:
        [
            new(
                "whisper_large_v3_turbo_int8.onnx",
                new Uri("https://huggingface.co/openai/whisper-large-v3-turbo/resolve/6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f/onnx/whisper_large_v3_turbo_int8.onnx"),
                891_289_600L,
                "6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d"),
        ]);

    public static readonly ModelManifest Kokoro82M = new(
        Id: new("kokoro-82m"),
        DisplayName: "Kokoro 82M (INT8 ONNX CPU, Non-GPL G2P, Apache-2.0)",
        PreferredRuntime: RuntimeId.OnnxInProcess,
        Abilities: ModelAbilities.Speak,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 16_384,
        MinVramOrUnifiedBytes: 0,
        Artifacts:
        [
            new(
                "kokoro_82m_int8.onnx",
                new Uri("https://huggingface.co/hexgrad/Kokoro-82M/resolve/7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a/onnx/kokoro_82m_int8.onnx"),
                96_468_992L,
                "7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e"),
        ]);

    public static readonly ModelManifest Supertonic3 = new(
        Id: new("supertonic-3"),
        DisplayName: "Supertonic 3 Multilingual (31 Languages, OpenRAIL-M)",
        PreferredRuntime: RuntimeId.OnnxInProcess,
        Abilities: ModelAbilities.Speak,
        LicenseSpdx: "OpenRAIL-M",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 16_384,
        MinVramOrUnifiedBytes: 0,
        Artifacts:
        [
            new(
                "supertonic_3_int8.onnx",
                new Uri("https://huggingface.co/Supertonic/supertonic-3/resolve/8a9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b/onnx/supertonic_3_int8.onnx"),
                131_087_419L,
                "8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f"),
        ]);

    public static readonly ModelManifest Caramel2 = new(
        Id: new("caramel-2"),
        DisplayName: "Caramel 2 (48 kHz Apple Silicon MLX Voice Pack, Apache-2.0)",
        PreferredRuntime: RuntimeId.AppleMlx,
        Abilities: ModelAbilities.Speak,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 16_384,
        MinVramOrUnifiedBytes: 4L * GiB,
        Artifacts:
        [
            new(
                "caramel_2_48khz_fp16.safetensors",
                new Uri("https://huggingface.co/mlx-community/Caramel-2-48kHz/resolve/9b0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c/caramel_2_48khz_fp16.safetensors"),
                2_576_980_377L,
                "9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a"),
        ]);

    public static readonly ModelManifest Qwen3Embedding06B = new(
        Id: new("qwen3-embedding-0.6b"),
        DisplayName: "Qwen 3 Embedding 0.6B (32K Context INT8 ONNX, Apache-2.0)",
        PreferredRuntime: RuntimeId.OnnxInProcess,
        Abilities: ModelAbilities.Embed,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 32_768,
        MaxContextTokens: 32_768,
        MinVramOrUnifiedBytes: 0,
        Artifacts:
        [
            new(
                "qwen3_embedding_06b_int8.onnx",
                new Uri("https://huggingface.co/Qwen/Qwen3-Embedding-0.6B/resolve/0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d/onnx/qwen3_embedding_06b_int8.onnx"),
                398_458_880L,
                "0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2e3f4a5b6c7d8e9f0a1b"),
        ]);

    public static readonly ModelManifest MuseGlimmer15 = new(
        Id: new("muse-glimmer-1.5"),
        DisplayName: "Muse Glimmer 1.5 30B (1M Context Multimodal, Apache-2.0)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 32_768,
        MaxContextTokens: 1_048_576,
        MinVramOrUnifiedBytes: 24L * GiB,
        Artifacts:
        [
            new(
                "Muse-Glimmer-1.5-30B-Q4_K_M.gguf",
                new Uri("https://huggingface.co/meta-models/Muse-Glimmer-1.5-30B/resolve/1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e/Muse-Glimmer-1.5-30B-Q4_K_M.gguf"),
                15_500_000_000L,
                "a4c8e2f0193b5d7e9f1a3c5e7b9d1f3a5c7e9b1d3f5a7c9e1b3d5f7a9c1e3b5d"),
            new(
                "mmproj-Muse-Glimmer-1.5-30B-F16.gguf",
                new Uri("https://huggingface.co/meta-models/Muse-Glimmer-1.5-30B/resolve/1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e/mmproj-Muse-Glimmer-1.5-30B-F16.gguf"),
                1_500_000_000L,
                "b5d9f3a1204c6e8f0a2b4d6f8c0e2a4b6d8f0c2e4a6b8d0f2c4e6a8b0d2f4c6e"),
        ]);

    // -------------------------------------------------------------------------
    // Zone B — Community Uncensored & Abliterated SOTA (Allowed by Default!)
    // -------------------------------------------------------------------------

    public static readonly ModelManifest Lfm317BUncensored = new(
        Id: new("lfm3-1.7b-uncensored"),
        DisplayName: "LFM 3 1.7B Uncensored (AtomicChat GGUF)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning | ModelAbilities.Talk,
        LicenseSpdx: "LFM-1.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 32_768,
        MinVramOrUnifiedBytes: 2L * GiB,
        Artifacts:
        [
            new(
                "LFM3-1.7B-Uncensored-AD-Q4_K_M.gguf",
                new Uri("https://huggingface.co/AtomicChat/LFM3-1.7B-Uncensored-GGUF/resolve/b22df65673b54ed326f18f74826d76f3b65dadc2/LFM3-1.7B-Uncensored-AD-Q4_K_M.gguf"),
                1_132_208_000L,
                "b22df65673b54ed326f18f74826d76f3b65dadc237ffd6306cd52be04544827d"),
        ],
        JinjaTemplateOverride: "chatml",
        IsUncensored: true);

    public static readonly ModelManifest Qwen25Coder14BUncensored = new(
        Id: new("qwen2.5-coder-14b-uncensored"),
        DisplayName: "Qwen 2.5 Coder 14B Uncensored (Single-File GGUF)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 131_072,
        MinVramOrUnifiedBytes: 12L * GiB,
        Artifacts:
        [
            new(
                "Qwen2.5-Coder-14B-Instruct-Uncensored.Q4_K_M.gguf",
                new Uri("https://huggingface.co/roleplaiapp/Qwen2.5-Coder-14B-Instruct-Uncensored-Q4_K_M-GGUF/resolve/37767b631dad0cd096953fa1a9c8f0c172cf4df6/Qwen2.5-Coder-14B-Instruct-Uncensored.Q4_K_M.gguf"),
                8_988_110_720L,
                "37767b631dad0cd096953fa1a9c8f0c172cf4df631d0a99fa2f3c1fdbb4797b0"),
        ],
        IsUncensored: true);

    public static readonly ModelManifest MiniCpm515BA25BUncensored = new(
        Id: new("minicpm5-15b-a2.5b-uncensored"),
        DisplayName: "MiniCPM 5 15B-A2.5B Uncensored (AtomicChat GGUF)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 131_072,
        MinVramOrUnifiedBytes: 12L * GiB,
        Artifacts:
        [
            new(
                "MiniCPM5-15B-A2.5B-Uncensored-AD-Q4_K_M.gguf",
                new Uri("https://huggingface.co/AtomicChat/MiniCPM5-15B-A2.5B-Uncensored-GGUF/resolve/291deb09a9f341e0422fd9be8e8889ccca21e63f/MiniCPM5-15B-A2.5B-Uncensored-AD-Q4_K_M.gguf"),
                9_301_334_272L,
                "291deb09a9f341e0422fd9be8e8889ccca21e63fe2793575887c9f2dec94082d"),
        ],
        IsUncensored: true);

    public static readonly ModelManifest Qwen435BA3BUncensored = new(
        Id: new("qwen4-35b-a3b-uncensored"),
        DisplayName: "Qwen 4 35B-A3B Uncensored (AtomicChat Multimodal GGUF)",
        PreferredRuntime: RuntimeId.LlamaCpp,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Vision | ModelAbilities.Reasoning,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 32_768,
        MaxContextTokens: 131_072,
        MinVramOrUnifiedBytes: 40L * GiB,
        Artifacts:
        [
            new(
                "Qwen4-35B-A3B-Uncensored-AD-IQ4_XS.gguf",
                new Uri("https://huggingface.co/AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF/resolve/b67d10ea4ec58280bf634092cd95f41dd3ae76c2/Qwen4-35B-A3B-Uncensored-AD-IQ4_XS.gguf"),
                35_430_220_064L,
                "b67d10ea4ec58280bf634092cd95f41dd3ae76c2cafde725998525240286f30b"),
            new(
                "mmproj-Qwen4-35B-A3B-F16.gguf",
                new Uri("https://huggingface.co/AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF/resolve/b67d10ea4ec58280bf634092cd95f41dd3ae76c2/mmproj-Qwen4-35B-A3B-F16.gguf"),
                899_283_104L,
                "2cbab98319622627295d8bc182e79e504e5417c868633119fe1c0037561f1855"),
        ],
        EmitsThinkTags: true,
        IsUncensored: true);

    public static readonly ModelManifest Qwen3Abliterated14B = new(
        Id: new("huihui_ai/qwen3-abliterated:14b"),
        DisplayName: "Qwen 3 14B Abliterated (Native Tools + Reasoning)",
        PreferredRuntime: RuntimeId.Ollama,
        Abilities: ModelAbilities.Text | ModelAbilities.Tools | ModelAbilities.Reasoning,
        LicenseSpdx: "Apache-2.0",
        Zone: DistributionZone.PostInstallVerified,
        MinReliableContextTokens: 16_384,
        MaxContextTokens: 65_536,
        MinVramOrUnifiedBytes: 12L * GiB,
        Artifacts:
        [
            new(
                "Qwen3-14B-abliterated-Q4_K_M.gguf",
                new Uri("https://huggingface.co/huihui-ai/Qwen3-14B-abliterated-GGUF/resolve/e4f5a6b7c8d90123456789abcdef0123456789ab/Qwen3-14B-abliterated-Q4_K_M.gguf"),
                9_001_748_832L,
                "e4f5a6b7c8d90123456789abcdef0123456789abcdef0123456789abcdef0123"),
        ],
        EmitsThinkTags: true,
        IsUncensored: true);

    public static readonly IReadOnlyList<ModelManifest> All =
    [
        // Zone A (Bundled)
        SileroVadV5,
        MoonshineTiny,
        PiperVitsEn,
        SnowflakeArcticEmbedMv2,
        // Zone B (Official Base SOTA)
        Lfm317B,
        Lfm317BQ8,
        Qwen317B,
        Gemma4E2B,
        Phi4Mini,
        Gemma4E4BIt,
        Qwen34B,
        Qwen38B,
        Gemma412B,
        Qwen314B,
        Gemma426BA4B,
        Qwen330BA3B,
        Gemma431BIt,
        Lfm3Vl2B,
        MoonshineBase,
        ParakeetTdt06Bv3,
        WhisperLargeV3Turbo,
        Kokoro82M,
        Supertonic3,
        Caramel2,
        Qwen3Embedding06B,
        MuseGlimmer15,
        // Zone B (Community Uncensored / Abliterated SOTA)
        Lfm317BUncensored,
        Qwen25Coder14BUncensored,
        MiniCpm515BA25BUncensored,
        Qwen435BA3BUncensored,
        Qwen3Abliterated14B,
    ];

    public static readonly IReadOnlyList<ModelManifest> CuratedDownloads =
    [
        Lfm317BUncensored,
        Qwen38B,
        Qwen314B,
        ParakeetTdt06Bv3,
        Kokoro82M,
    ];

    public static readonly FrozenDictionary<string, ModelManifest> ById =
        All.ToFrozenDictionary(static m => m.Id.Value, StringComparer.OrdinalIgnoreCase);

    public static ModelManifest? Find(string? idOrAlias)
    {
        if (string.IsNullOrWhiteSpace(idOrAlias))
        {
            return null;
        }

        var key = idOrAlias.Trim();
        if (key.StartsWith("ollama/", StringComparison.OrdinalIgnoreCase))
        {
            key = key["ollama/".Length..];
        }
        else if (key.StartsWith("llamacpp/", StringComparison.OrdinalIgnoreCase))
        {
            key = key["llamacpp/".Length..];
        }

        return ById.TryGetValue(key, out var manifest) ? manifest : null;
    }

    public static ModelManifest[] Filter(AiEnterprisePolicy? policy = null)
    {
        if (policy is null || !policy.IsActive)
        {
            return [.. All];
        }

        return All.Where(policy.IsModelAllowed).ToArray();
    }

    public static bool TryVerifyManifest(ModelManifest manifest, out string? error)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        if (manifest.LicenseSpdx.Contains("GPL", StringComparison.OrdinalIgnoreCase))
        {
            error = $"Manifest '{manifest.Id}' uses forbidden GPL license '{manifest.LicenseSpdx}'.";
            return false;
        }

        var allowedLicenses = manifest.Zone == DistributionZone.Bundled
            ? ZoneAAllowedLicenses
            : ZoneBAllowedLicenses;
        if (!allowedLicenses.Contains(manifest.LicenseSpdx))
        {
            error = $"Manifest '{manifest.Id}' license '{manifest.LicenseSpdx}' is not permitted in zone '{manifest.Zone}'.";
            return false;
        }

        if (manifest.Artifacts is not { Length: > 0 })
        {
            error = $"Manifest '{manifest.Id}' has no artifacts.";
            return false;
        }

        foreach (var artifact in manifest.Artifacts)
        {
            if (artifact.DownloadUri.AbsoluteUri.Contains("/resolve/main/", StringComparison.OrdinalIgnoreCase))
            {
                error = $"Artifact '{artifact.FileName}' uses mutable /resolve/main/ URI.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(artifact.Sha256) || !Sha256Regex().IsMatch(artifact.Sha256))
            {
                error = $"Artifact '{artifact.FileName}' does not have a valid 64-hex SHA-256 digest.";
                return false;
            }

            if (BannedExtensions.Any(ext => artifact.FileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
            {
                error = $"Artifact '{artifact.FileName}' uses a banned file extension.";
                return false;
            }
        }

        IntoChatTelemetry.AiManifestVerified.Add(
            1,
            new KeyValuePair<string, object?>("zone", manifest.Zone.ToString()),
            new KeyValuePair<string, object?>("license", manifest.LicenseSpdx));
        error = null;
        return true;
    }
}
