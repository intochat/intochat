using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Devices;

namespace IntoChat.Sdk.AI.Manifests;

[JsonConverter(typeof(JsonStringEnumConverter<HardwareTier>))]
public enum HardwareTier
{
    Tier0 = 0,
    Tier1 = 1,
    Tier2 = 2,
    Tier3 = 3,
    Tier4 = 4,
}

/// <summary>
/// Maps device hardware capabilities onto Hardware Tiers 0-4 and selects policy-compliant
/// default <see cref="ModelManifest"/> entries for all 8 <see cref="ModelRole"/> capabilities.
/// </summary>
public static class HardwareTierSelector
{
    private const long GiB = 1024L * 1024L * 1024L;

    private static long ThresholdGiB(int gib) => (long)(gib * GiB * 0.93);

    public static HardwareTier SelectTier(HardwareCapabilityProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Classify(profile.RamBytes, profile.VramBytes, profile.Accelerators ?? []);
    }

    public static HardwareTier SelectTier(Hardware hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        return Classify(hardware.RamBytes, hardware.VramBytes, hardware.Accelerators ?? []);
    }

    public static IReadOnlyDictionary<ModelRole, ModelManifest> SelectDefaultManifests(
        HardwareCapabilityProfile profile,
        AiEnterprisePolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var tier = SelectTier(profile);
        var accelerators = profile.Accelerators ?? [];
        var isMetal = accelerators.Contains(Accelerator.Metal);
        var hasNpu = accelerators.Contains(Accelerator.Npu);

        var result = new Dictionary<ModelRole, ModelManifest>(8);
        foreach (var role in Enum.GetValues<ModelRole>())
        {
            var candidates = CandidatesFor(role, tier, profile.VramBytes, profile.RamBytes, isMetal, hasNpu);
            ModelManifest? chosen = null;
            foreach (var candidate in candidates)
            {
                if (policy is null || !policy.IsActive || policy.IsModelAllowed(candidate))
                {
                    chosen = candidate;
                    break;
                }
            }

            if (chosen is null)
            {
                var required = RoleNeeds.Of(role);
                chosen = OfficialModelCatalog.Filter(policy)
                    .FirstOrDefault(m => (m.Abilities & required) == required)
                    ?? OfficialModelCatalog.Filter(policy).FirstOrDefault()
                    ?? OfficialModelCatalog.Qwen317B;
            }

            result[role] = chosen;
        }

        return result;
    }

    private static HardwareTier Classify(long ramBytes, long vramBytes, IReadOnlyList<Accelerator> accelerators)
    {
        var isMetal = accelerators.Contains(Accelerator.Metal);
        var hasCuda = accelerators.Contains(Accelerator.Cuda);
        var hasNpu = accelerators.Contains(Accelerator.Npu);

        // Tier 4: 48 GB+ dedicated VRAM, 128 GB DGX Spark (CUDA unified), or 96 GB+ Mac Studio Ultra
        if (vramBytes >= ThresholdGiB(48)
            || ((hasCuda || isMetal) && ramBytes >= ThresholdGiB(96)))
        {
            return HardwareTier.Tier4;
        }

        // Tier 3: 16-24 GB VRAM or 48-64 GB Apple Silicon unified memory
        if (vramBytes >= ThresholdGiB(16)
            || (isMetal && ramBytes >= ThresholdGiB(48)))
        {
            return HardwareTier.Tier3;
        }

        // Tier 2: 8-12 GB VRAM or 24-32 GB Apple Silicon unified memory
        if (vramBytes >= ThresholdGiB(8)
            || (isMetal && ramBytes >= ThresholdGiB(24)))
        {
            return HardwareTier.Tier2;
        }

        // Tier 1: 16 GB Laptop / Copilot+ NPU / 16 GB Apple Silicon
        if (ramBytes >= ThresholdGiB(16) || hasNpu)
        {
            return HardwareTier.Tier1;
        }

        // Tier 0: 8 GB CPU / thin-client / mobile
        return HardwareTier.Tier0;
    }

    private static ModelManifest[] CandidatesFor(
        ModelRole role,
        HardwareTier tier,
        long vramBytes,
        long ramBytes,
        bool isMetal,
        bool hasNpu)
        => role switch
        {
            ModelRole.Light => tier switch
            {
                HardwareTier.Tier0 => [OfficialModelCatalog.Lfm317BUncensored, OfficialModelCatalog.Lfm317B, OfficialModelCatalog.Qwen317B, OfficialModelCatalog.Gemma4E2B],
                HardwareTier.Tier1 when hasNpu => [OfficialModelCatalog.Phi4Mini, OfficialModelCatalog.Gemma4E2B, OfficialModelCatalog.Qwen317B],
                HardwareTier.Tier1 => [OfficialModelCatalog.Lfm317BUncensored, OfficialModelCatalog.Lfm317B, OfficialModelCatalog.Gemma4E2B, OfficialModelCatalog.Qwen317B],
                HardwareTier.Tier2 or HardwareTier.Tier3 => [OfficialModelCatalog.Lfm317BQ8, OfficialModelCatalog.Qwen34B, OfficialModelCatalog.Gemma4E2B, OfficialModelCatalog.Qwen317B],
                _ => [OfficialModelCatalog.Qwen34B, OfficialModelCatalog.Gemma4E2B, OfficialModelCatalog.Qwen317B],
            },
            ModelRole.Medium => tier switch
            {
                HardwareTier.Tier0 => [OfficialModelCatalog.Lfm317BUncensored, OfficialModelCatalog.Qwen317B, OfficialModelCatalog.Gemma4E2B],
                HardwareTier.Tier1 => [OfficialModelCatalog.Gemma4E4BIt, OfficialModelCatalog.Qwen34B, OfficialModelCatalog.Gemma4E2B],
                HardwareTier.Tier2 => [OfficialModelCatalog.Qwen38B, OfficialModelCatalog.Gemma412B, OfficialModelCatalog.Gemma4E4BIt],
                HardwareTier.Tier3 => [OfficialModelCatalog.Qwen314B, OfficialModelCatalog.Gemma426BA4B, OfficialModelCatalog.Qwen38B],
                _ => [OfficialModelCatalog.Qwen330BA3B, OfficialModelCatalog.Qwen314B, OfficialModelCatalog.Gemma431BIt],
            },
            ModelRole.Hard => tier switch
            {
                HardwareTier.Tier0 => [OfficialModelCatalog.Qwen34B, OfficialModelCatalog.Qwen317B],
                HardwareTier.Tier1 => [OfficialModelCatalog.Qwen38B, OfficialModelCatalog.Qwen34B],
                HardwareTier.Tier2 when vramBytes >= ThresholdGiB(12) => [OfficialModelCatalog.Qwen314B, OfficialModelCatalog.Qwen38B],
                HardwareTier.Tier2 => [OfficialModelCatalog.Qwen38B, OfficialModelCatalog.Qwen314B],
                HardwareTier.Tier3 when vramBytes >= ThresholdGiB(24) || (isMetal && ramBytes >= ThresholdGiB(48)) => [OfficialModelCatalog.Qwen330BA3B, OfficialModelCatalog.Gemma431BIt, OfficialModelCatalog.Qwen314B],
                HardwareTier.Tier3 => [OfficialModelCatalog.Qwen3Abliterated14B, OfficialModelCatalog.Qwen314B, OfficialModelCatalog.Qwen25Coder14BUncensored],
                _ => [OfficialModelCatalog.Qwen435BA3BUncensored, OfficialModelCatalog.Gemma431BIt, OfficialModelCatalog.Qwen330BA3B],
            },
            ModelRole.Vision => tier switch
            {
                HardwareTier.Tier0 => [OfficialModelCatalog.Lfm3Vl2B, OfficialModelCatalog.Gemma4E2B],
                HardwareTier.Tier1 => [OfficialModelCatalog.Gemma4E4BIt, OfficialModelCatalog.Gemma4E2B],
                HardwareTier.Tier2 => [OfficialModelCatalog.Gemma412B, OfficialModelCatalog.Gemma4E4BIt],
                HardwareTier.Tier3 => [OfficialModelCatalog.Gemma426BA4B, OfficialModelCatalog.Gemma412B],
                _ => [OfficialModelCatalog.Gemma431BIt, OfficialModelCatalog.Gemma426BA4B],
            },
            ModelRole.Hear => tier switch
            {
                HardwareTier.Tier0 => [OfficialModelCatalog.MoonshineTiny, OfficialModelCatalog.SileroVadV5],
                HardwareTier.Tier1 => [OfficialModelCatalog.ParakeetTdt06Bv3, OfficialModelCatalog.MoonshineBase, OfficialModelCatalog.MoonshineTiny],
                HardwareTier.Tier2 => [OfficialModelCatalog.ParakeetTdt06Bv3, OfficialModelCatalog.WhisperLargeV3Turbo, OfficialModelCatalog.MoonshineBase],
                _ => [OfficialModelCatalog.WhisperLargeV3Turbo, OfficialModelCatalog.ParakeetTdt06Bv3, OfficialModelCatalog.MoonshineBase],
            },
            ModelRole.Speak => tier switch
            {
                HardwareTier.Tier0 => [OfficialModelCatalog.PiperVitsEn, OfficialModelCatalog.Kokoro82M],
                HardwareTier.Tier1 => [OfficialModelCatalog.Kokoro82M, OfficialModelCatalog.PiperVitsEn],
                _ when isMetal => [OfficialModelCatalog.Caramel2, OfficialModelCatalog.Kokoro82M, OfficialModelCatalog.PiperVitsEn],
                _ => [OfficialModelCatalog.Kokoro82M, OfficialModelCatalog.PiperVitsEn],
            },
            ModelRole.Talk => tier switch
            {
                HardwareTier.Tier0 => [OfficialModelCatalog.Lfm317BUncensored, OfficialModelCatalog.Qwen317B, OfficialModelCatalog.Gemma4E2B],
                HardwareTier.Tier1 when hasNpu => [OfficialModelCatalog.Phi4Mini, OfficialModelCatalog.Gemma4E2B, OfficialModelCatalog.Qwen317B],
                HardwareTier.Tier1 => [OfficialModelCatalog.Lfm317BUncensored, OfficialModelCatalog.Gemma4E2B, OfficialModelCatalog.Qwen317B],
                _ => [OfficialModelCatalog.Lfm317BQ8, OfficialModelCatalog.Qwen34B, OfficialModelCatalog.Gemma4E2B],
            },
            ModelRole.Embed => tier switch
            {
                HardwareTier.Tier0 or HardwareTier.Tier1 => [OfficialModelCatalog.SnowflakeArcticEmbedMv2, OfficialModelCatalog.Qwen3Embedding06B],
                _ => [OfficialModelCatalog.Qwen3Embedding06B, OfficialModelCatalog.SnowflakeArcticEmbedMv2],
            },
            _ => [OfficialModelCatalog.Qwen38B],
        };
}
