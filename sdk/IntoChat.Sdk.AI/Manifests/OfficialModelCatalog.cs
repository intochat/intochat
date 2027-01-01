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
    // Zone A — Bundled Installer (MIT / Apache-2.0 ONLY)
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
                new Uri("https://huggingface.co/istupakov/silero-vad-onnx/resolve/4eb445749f1adca3812a6a971e870c7d344d733d/silero_vad.onnx"),
                2_204_103L,
                "f6f4407b41e05e277e7f5cfd9b9ae957b1dfe763c6076a934734c0b448e09b31"),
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
                new Uri("https://huggingface.co/UsefulSensors/moonshine/resolve/48b4e427b587bcf67797a5be706d6ddc4a298149/onnx/merged/tiny/quantized/decoder_model_merged.onnx"),
                20_243_286L,
                "eed87831c3a6103534aae7d47a5d485025c659a1323901513961c39fe8a1a367"),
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
                new Uri("https://huggingface.co/rhasspy/piper-voices/resolve/b35e8d70c72a6e090b48d2886a80bce91d8a9593/en/en_US/lessac/medium/en_US-lessac-medium.onnx"),
                63_201_294L,
                "5efe09e69902187827af646e1a6e9d269dee769f9877d17b16b1b46eeaaf019f"),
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
                new Uri("https://huggingface.co/Snowflake/snowflake-arctic-embed-m-v2.0/resolve/95c2741480856aa9666782eb4afe11959938017f/onnx/model_int8.onnx"),
                310_916_060L,
                "03d923bb1850ebdccb068e2f3abd8aa43fe81c50d07d037ef103fe3d0fb78e3b"),
            new(
                "tokenizer.json",
                new Uri("https://huggingface.co/Snowflake/snowflake-arctic-embed-m-v2.0/resolve/95c2741480856aa9666782eb4afe11959938017f/tokenizer.json"),
                17_083_009L,
                "f1cc44ad7faaeec47241864835473fd5403f2da94673f3f764a77ebcb0a803ec"),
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
                new Uri("https://huggingface.co/LiquidAI/LFM3-1.7B-GGUF/resolve/cd0c74c575b5c416f3011b5b4c298077f26ca8c2/LFM3-1.7B-Q4_K_M.gguf"),
                1_099_627_808L,
                "3793e1e6e2266919d6e015287221b41100175a98eddaba92e111aed3b05c93c4"),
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
                new Uri("https://huggingface.co/LiquidAI/LFM3-1.7B-GGUF/resolve/cd0c74c575b5c416f3011b5b4c298077f26ca8c2/LFM3-1.7B-Q8_0.gguf"),
                1_846_238_496L,
                "8f6b24182258205e9e01e21f1f24a1f208c1e8115578825d202ce39976af20b6"),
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
                "Qwen3-1.7B-Q8_0.gguf",
                new Uri("https://huggingface.co/Qwen/Qwen3-1.7B-GGUF/resolve/90862c4b9d2787eaed51d12237eafdfe7c5f6077/Qwen3-1.7B-Q8_0.gguf"),
                1_834_426_016L,
                "061b54daade076b5d3362dac252678d17da8c68f07560be70818cace6590cb1a"),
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
                "gemma-4-E2B-it-Q4_0.gguf",
                new Uri("https://huggingface.co/ggml-org/gemma-4-E2B-it-GGUF/resolve/2a8538c2e2d4687953a86c422c7c623cfd022880/gemma-4-E2B-it-Q4_0.gguf"),
                2_841_481_184L,
                "8e30dff3ac4c8434c49a7036fa15564bdbb6044e42bf04550bf1a096ad7e6a52"),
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
                new Uri("https://huggingface.co/microsoft/Phi-4-mini-instruct-onnx/resolve/fc04c8f93df696602fd9f300a30d1bf2e3081347/gpu/gpu-int4-rtn-block-32/model.onnx"),
                286_690L,
                "f8ff300b85719f79f1c220c88575626c62cc772a228244a6b96031d1a8d25250"),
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
                "gemma-4-E4B-it-Q4_0.gguf",
                new Uri("https://huggingface.co/ggml-org/gemma-4-E4B-it-GGUF/resolve/8903cb408c7df39cde2ed15fac397e6d7be92951/gemma-4-E4B-it-Q4_0.gguf"),
                4_590_807_392L,
                "a555b900214b477d8880e7832e0b8925e139b0159640036b09fe472b6f2097f2"),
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
                new Uri("https://huggingface.co/Qwen/Qwen3-4B-GGUF/resolve/bc640142c66e1fdd12af0bd68f40445458f3869b/Qwen3-4B-Q4_K_M.gguf"),
                2_497_280_256L,
                "7485fe6f11af29433bc51cab58009521f205840f5b4ae3a32fa7f92e8534fdf5"),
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
                new Uri("https://huggingface.co/Qwen/Qwen3-8B-GGUF/resolve/7c41481f57cb95916b40956ab2f0b139b296d974/Qwen3-8B-Q4_K_M.gguf"),
                5_027_783_488L,
                "d98cdcbd03e17ce47681435b5150e34c1417f50b5c0019dd560e4882c5745785"),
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
                "gemma-4-12B-it-Q4_0.gguf",
                new Uri("https://huggingface.co/ggml-org/gemma-4-12B-it-GGUF/resolve/501d13dba70e3c02b1b12c78fd9e6b08ad413960/gemma-4-12B-it-Q4_0.gguf"),
                7_219_673_216L,
                "3712b9bd32cae83a22f67ee7a4466d8d7a4f21646ac8a07d19bf9418e8767a70"),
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
                new Uri("https://huggingface.co/Qwen/Qwen3-14B-GGUF/resolve/530227a7d994db8eca5ab5ced2fb692b614357fd/Qwen3-14B-Q4_K_M.gguf"),
                9_001_752_960L,
                "500a8806e85ee9c83f3ae08420295592451379b4f8cf2d0f41c15dffeb6b81f0"),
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
                "gemma-4-26B-A4B-it-Q4_0.gguf",
                new Uri("https://huggingface.co/ggml-org/gemma-4-26B-A4B-it-GGUF/resolve/1ca99aae748b4b01f609fa51eb23682ee5f00b85/gemma-4-26B-A4B-it-Q4_0.gguf"),
                14_618_145_824L,
                "d208665ab1cd3a69f7a9a4bc59430e8448c8093d9b06334f566ac59d6d504a03"),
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
                new Uri("https://huggingface.co/Qwen/Qwen3-30B-A3B-GGUF/resolve/e4d4bafdfb96a411a163846265362aceb0b9c63a/Qwen3-30B-A3B-Q4_K_M.gguf"),
                18_556_685_824L,
                "0d003f6662faee786ed5da3e31b29c978de5ae5d275c8794c606a7f3c01aa8f5"),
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
                "gemma-4-31B-it-Q4_0.gguf",
                new Uri("https://huggingface.co/ggml-org/gemma-4-31B-it-GGUF/resolve/f39d380138390ea246513ff0f087352f3cfc3a1b/gemma-4-31B-it-Q4_0.gguf"),
                17_992_313_088L,
                "031dc1c5fa9c5a0abbf3c39c5173fb2af65f5ac2dc2a090268561d3c72dcd834"),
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
                new Uri("https://huggingface.co/LiquidAI/LFM3-VL-2B-GGUF/resolve/1add221a5ea6c047fcf1eaaf2d247939d7cf8849/LFM3-VL-2B-Q4_K_M.gguf"),
                1_099_627_808L,
                "56dac2e192ff0d9ab8507f4f1aeb4aed0463449bbbefaac79497f041c95f21eb"),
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
                new Uri("https://huggingface.co/UsefulSensors/moonshine/resolve/48b4e427b587bcf67797a5be706d6ddc4a298149/onnx/merged/base/quantized/decoder_model_merged.onnx"),
                42_498_870L,
                "cc9f3cd6698a369c6008b41aa60aa3fb3322e7f03c9bdf19d8e6b7200afca4f3"),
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
                new Uri("https://huggingface.co/istupakov/parakeet-tdt-0.6b-v3-onnx/resolve/14bad591109f9512ad41f964d38c55b3c5d4a67e/decoder_joint-model.int8.onnx"),
                23_543_873L,
                "4a4a463225c6fb65618ce2d26b4a38e825a372a170b7dcbc1cd23a3e6d6dc5b0"),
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
                new Uri("https://huggingface.co/onnx-community/whisper-large-v3-turbo/resolve/20ccdf3fb3c2a33b7f66a4da0ce50b4b1c2db0c0/onnx/decoder_model_int8.onnx"),
                439_684_851L,
                "b54c67a80cf31304d75b8d525393e8758c23f848027d4fa916f26077e9f4bde2"),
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
                new Uri("https://huggingface.co/onnx-community/Kokoro-82M-v1.0-ONNX/resolve/1939ad2a8e416c0acfeecc08a694d14ef25f2231/onnx/model_uint8.onnx"),
                177_464_632L,
                "6607a397d77b8514065420b7c1e7320117f7aabfdb45ce15f0050c5b0fe75aea"),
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
                new Uri("https://huggingface.co/open-world-group/Supertonic-3-ONNX/resolve/0642207fc25f1a390cde0d7a4536de477d372b4a/onnx/latent_denoiser.onnx"),
                256_476_254L,
                "609b154fc5d7a275cace0494ac2e80de550e1de4cd6d8099045a9664e958c694"),
        ]);

    public static readonly ModelManifest Caramel2 = new(
        Id: new("caramel-2"),
        DisplayName: "Caramel 2 (Apple Silicon MLX Voice Pack, Apache-2.0)",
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
                "kokoro-v1_0.safetensors",
                new Uri("https://huggingface.co/mlx-community/Kokoro-82M-bf16/resolve/a71e4d38b236d968966a2002c4c895dbd12b1c3c/kokoro-v1_0.safetensors"),
                327_115_152L,
                "4e9ecdf03b8b6cf906070390237feda473dc13327cb8d56a43deaa374c02acd8"),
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
                new Uri("https://huggingface.co/onnx-community/Qwen3-Embedding-0.6B-ONNX/resolve/c25a394dd583836952667c12f008335071b3f43d/onnx/model_int8.onnx"),
                613_527_539L,
                "6d0ea863f78b4a84afa3c7fcba1ec341572b5e28121aef77b7092b1dfdf679c7"),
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
                "Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf",
                new Uri("https://huggingface.co/meta-models/Muse-Glimmer-1.5-30B-GGUF/resolve/916bf4e6737f6e99751310a7d4c569f21da516aa/Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf"),
                15_686_273_440L,
                "ded20b3bb3e98b9872a53e6e4c59b4b2e4c77d793c9559ac5c534d415addeb91"),
            new(
                "mmproj-Muse-Glimmer-1.5-30B-INT4.gguf",
                new Uri("https://huggingface.co/meta-models/Muse-Glimmer-1.5-30B-GGUF/resolve/916bf4e6737f6e99751310a7d4c569f21da516aa/mmproj-Muse-Glimmer-1.5-30B-INT4.gguf"),
                1_664_293_760L,
                "7b7ccaf0d05732d42c6c41add16616086cffdf426c7c55b9460db82429da2827"),
        ]);

    // -------------------------------------------------------------------------
    // Zone B — Community Uncensored & Abliterated SOTA (Allowed by Default!)
    // -------------------------------------------------------------------------

    public static readonly ModelManifest Lfm317BUncensored = new(
        Id: new("lfm3-1.7b-uncensored"),
        DisplayName: "LFM 3 1.7B Uncensored (On-Device GGUF)",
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
                new Uri("https://huggingface.co/AtomicChat/LFM3-1.7B-Uncensored-GGUF/resolve/3ad712542eb9de349dbd28f2739b69c925cdec7d/LFM3-1.7B-Uncensored-AD-Q4_K_M.gguf"),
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
                new Uri("https://huggingface.co/roleplaiapp/Qwen2.5-Coder-14B-Instruct-Uncensored-Q4_K_M-GGUF/resolve/3fbc1a223a74ae9af5b8ac2e74e8b983424b15a6/Qwen2.5-Coder-14B-Instruct-Uncensored.Q4_K_M.gguf"),
                8_988_110_720L,
                "37767b631dad0cd096953fa1a9c8f0c172cf4df631d0a99fa2f3c1fdbb4797b0"),
        ],
        IsUncensored: true);

    public static readonly ModelManifest MiniCpm515BA25BUncensored = new(
        Id: new("minicpm5-15b-a2.5b-uncensored"),
        DisplayName: "MiniCPM 5 15B-A2.5B Uncensored (On-Device GGUF)",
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
                new Uri("https://huggingface.co/AtomicChat/MiniCPM5-15B-A2.5B-Uncensored-GGUF/resolve/cdc47a4106408f139b57c5cb36185cd9c2696c0c/MiniCPM5-15B-A2.5B-Uncensored-AD-Q4_K_M.gguf"),
                9_301_334_272L,
                "291deb09a9f341e0422fd9be8e8889ccca21e63fe2793575887c9f2dec94082d"),
        ],
        IsUncensored: true);

    public static readonly ModelManifest Qwen435BA3BUncensored = new(
        Id: new("qwen4-35b-a3b-uncensored"),
        DisplayName: "Qwen 4 35B-A3B Uncensored (On-Device Multimodal GGUF)",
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
                "Qwen4-35B-A3B-Uncensored-AD-IQ4_XS-00001-of-00002.gguf",
                new Uri("https://huggingface.co/AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF/resolve/15a106ab34b68be0f4198355b9292c4d92fa9a3b/Qwen4-35B-A3B-Uncensored-AD-IQ4_XS-00001-of-00002.gguf"),
                22_629_933_344L,
                "75b95aff33b71cbe5d90eb971aa3e98864f77eb46bb27321ff096f10f5f51135"),
            new(
                "Qwen4-35B-A3B-Uncensored-AD-IQ4_XS-00002-of-00002.gguf",
                new Uri("https://huggingface.co/AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF/resolve/15a106ab34b68be0f4198355b9292c4d92fa9a3b/Qwen4-35B-A3B-Uncensored-AD-IQ4_XS-00002-of-00002.gguf"),
                12_800_286_912L,
                "e9fc67c0527a3c4f3e38f58da39378a276bd32f9b4583968964c75e45ac0b1f4"),
            new(
                "mmproj-Qwen4-35B-A3B-F16.gguf",
                new Uri("https://huggingface.co/AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF/resolve/15a106ab34b68be0f4198355b9292c4d92fa9a3b/mmproj-Qwen4-35B-A3B-F16.gguf"),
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
                "huihui-ai_Qwen3-14B-abliterated-Q4_K_M.gguf",
                new Uri("https://huggingface.co/bartowski/huihui-ai_Qwen3-14B-abliterated-GGUF/resolve/623c0f3fc42a4699d4583fb16e022942c003d1b7/huihui-ai_Qwen3-14B-abliterated-Q4_K_M.gguf"),
                9_001_749_568L,
                "d76889059a3bfab30bc565012a0184827ff2bdc10197f6babc24541b98451dbe"),
        ],
        EmitsThinkTags: true,
        IsUncensored: true);

    public static readonly ModelManifest MuseGlimmer15Uncensored = new(
        Id: new("muse-glimmer-1.5-uncensored"),
        DisplayName: "Muse Glimmer 1.5 30B Uncensored (1M Context Multimodal, Apache-2.0)",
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
                "Muse-Glimmer-1.5-30B-Uncensored-Q4_K_M.gguf",
                new Uri("https://huggingface.co/AtomicChat/Muse-Glimmer-1.5-30B-Uncensored-GGUF/resolve/c4b679d3abdb77d18bfb3c8bab7cf8848471c458/Muse-Glimmer-1.5-30B-Uncensored-Q4_K_M.gguf"),
                16_935_316_192L,
                "8550cacbb313e343263de526873a3b2300da712b92e7600be4e3b1301c7381a3"),
            new(
                "mmproj-Muse-Glimmer-1.5-30B-Uncensored-BF16.gguf",
                new Uri("https://huggingface.co/AtomicChat/Muse-Glimmer-1.5-30B-Uncensored-GGUF/resolve/c4b679d3abdb77d18bfb3c8bab7cf8848471c458/mmproj-Muse-Glimmer-1.5-30B-Uncensored-BF16.gguf"),
                3_852_786_720L,
                "96ae317bb6741636efe642451abe709c223b6d435977b0ba3134e0483ad2f057"),
        ],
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
        MuseGlimmer15Uncensored,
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

    public static bool MatchesInstalledModel(ModelManifest manifest, IEnumerable<string>? installedModelIds)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (installedModelIds is null)
        {
            return false;
        }

        var manifestNorm = NormalizeModelToken(manifest.Id.Value);
        var artifactNorms = manifest.Artifacts
            .Select(static a => NormalizeModelToken(Path.GetFileNameWithoutExtension(a.FileName)))
            .Where(static n => n.Length > 0)
            .ToArray();

        foreach (var raw in installedModelIds)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (string.Equals(raw, manifest.Id.Value, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var stripped = raw.Trim();
            var slashIdx = stripped.IndexOf('/', StringComparison.Ordinal);
            if (slashIdx >= 0 && slashIdx + 1 < stripped.Length)
            {
                stripped = stripped[(slashIdx + 1)..];
            }

            var candidateNorm = NormalizeModelToken(stripped);
            if (candidateNorm.Length == 0)
            {
                continue;
            }

            if (candidateNorm.Equals(manifestNorm, StringComparison.Ordinal)
                || candidateNorm.Contains(manifestNorm, StringComparison.Ordinal)
                || manifestNorm.Contains(candidateNorm, StringComparison.Ordinal))
            {
                return true;
            }

            foreach (var art in artifactNorms)
            {
                if (candidateNorm.Equals(art, StringComparison.Ordinal)
                    || candidateNorm.Contains(art, StringComparison.Ordinal)
                    || art.Contains(candidateNorm, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string NormalizeModelToken(string raw)
    {
        var clean = raw
            .Replace(".gguf", "", StringComparison.OrdinalIgnoreCase)
            .Replace(".Q4_K_M", "", StringComparison.OrdinalIgnoreCase)
            .Replace("-Q4_K_M", "", StringComparison.OrdinalIgnoreCase)
            .Replace(".Q5_K_M", "", StringComparison.OrdinalIgnoreCase)
            .Replace("-Q5_K_M", "", StringComparison.OrdinalIgnoreCase)
            .Replace(".Q8_0", "", StringComparison.OrdinalIgnoreCase)
            .Replace("-Q8_0", "", StringComparison.OrdinalIgnoreCase)
            .Replace("-AD", "", StringComparison.OrdinalIgnoreCase);

        Span<char> buf = stackalloc char[clean.Length];
        var pos = 0;
        foreach (var ch in clean)
        {
            if (char.IsLetterOrDigit(ch))
            {
                buf[pos++] = char.ToLowerInvariant(ch);
            }
        }

        return new string(buf[..pos]);
    }
}
