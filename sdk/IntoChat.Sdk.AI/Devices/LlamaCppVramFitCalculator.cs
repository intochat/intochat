using System.Globalization;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.AI.Models;
using IntoChat.Telemetry;

namespace IntoChat.Sdk.AI.Devices;

public sealed record LlamaCppVramFitVerdict(
    ModelId ModelId,
    long WeightsBytes,
    long EstimatedKvCacheBytes,
    long OsAndVoiceReserveBytes,
    long TotalRequiredVramBytes,
    long AvailableVramBytes,
    bool FitsPureVram,
    bool RequiresCpuMoeOffload,
    int EstimatedTokensPerSecondMin,
    int EstimatedTokensPerSecondMax,
    string Summary);

public sealed record HardwareReadinessTierSummary(
    string ReadinessTier,
    string RecommendedModelId,
    Fit RecommendedFit,
    int RecommendedContextTokens,
    string Summary);

public static class LlamaCppVramFitCalculator
{
    private const long MiB = 1024L * 1024L;
    private const long GiB = 1024L * MiB;
    public const long DefaultDesktopReserveCpuPerceptionBytes = 1_843L * MiB; // ~1.8 GiB DWM/Flutter (0 MB GPU perception)
    public const long LegacyGpuVoiceReserveBytes = 4_608L * MiB;

    public static LlamaCppVramFitVerdict Evaluate(
        LlamaCppModelSpec spec,
        int contextWindowTokens,
        Hardware hardware,
        long? osAndVoiceReserveBytes = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(hardware);

        var maxCtx = Math.Max(2048, spec.MaxContextTokens);
        var clampedCtx = Math.Clamp(contextWindowTokens, 2048, maxCtx);
        var reserve = osAndVoiceReserveBytes ?? DefaultDesktopReserveCpuPerceptionBytes;
        var weightsBytes = spec.TotalBytes;
        var kvBytesPerToken = ResolveKvBytesPerToken(spec, weightsBytes);
        var scratchBytes = 384L * MiB + (spec.UsesHybridGlobalAttention ? 40L * MiB : 0L);
        var kvAndScratch = (clampedCtx * kvBytesPerToken) + scratchBytes;
        var totalRequired = weightsBytes + kvAndScratch + reserve;
        var vramBytes = ResolveAvailableVramBytes(hardware);

        var fitsPureVram = vramBytes >= totalRequired;
        var requiresCpuMoe = !fitsPureVram && spec.IsSparseMoe && weightsBytes > (long)(vramBytes * 0.85);
        var (tokMin, tokMax) = EstimateThroughput(fitsPureVram, requiresCpuMoe, spec.IsSparseMoe, weightsBytes);
        var summary = BuildSummary(fitsPureVram, requiresCpuMoe, weightsBytes, kvAndScratch, reserve, totalRequired, vramBytes, tokMin, tokMax);

        IntoChatTelemetry.AiVramFitEvaluated.Add(
            1,
            new KeyValuePair<string, object?>("tier", (int)HardwareTierSelector.SelectTier(hardware)),
            new KeyValuePair<string, object?>("fits_pure_vram", fitsPureVram));

        return new LlamaCppVramFitVerdict(
            spec.Id, weightsBytes, kvAndScratch, reserve, totalRequired, vramBytes,
            fitsPureVram, requiresCpuMoe, tokMin, tokMax, summary);
    }

    public static LlamaCppVramFitVerdict? RecommendBestPureVramUncensored(
        Hardware hardware,
        int contextWindowTokens = 16_384,
        bool preferHighThroughputMoe = true)
    {
        ArgumentNullException.ThrowIfNull(hardware);

        LlamaCppModelSpec[] ordered = preferHighThroughputMoe
            ? [LlamaCppModels.Qwen435BA3BUncensored, LlamaCppModels.MiniCpm515BA25BUncensored, LlamaCppModels.Qwen25Coder14BUncensored, LlamaCppModels.Lfm317BUncensored]
            : [LlamaCppModels.Qwen435BA3BUncensored, LlamaCppModels.Qwen25Coder14BUncensored, LlamaCppModels.MiniCpm515BA25BUncensored, LlamaCppModels.Lfm317BUncensored];

        foreach (var spec in ordered)
        {
            var verdict = Evaluate(spec, contextWindowTokens, hardware);
            if (verdict.FitsPureVram) { return verdict; }
        }

        return null;
    }

    internal static long ResolveKvBytesPerToken(LlamaCppModelSpec spec, long weightsBytes)
    {
        if (spec.UsesHybridGlobalAttention && spec.GlobalAttentionLayers > 0 && spec.KvHeads > 0)
        {
            return 2L * spec.GlobalAttentionLayers * spec.KvHeads * 128L;
        }

        return weightsBytes <= 2L * GiB ? 18_432L : weightsBytes <= 11L * GiB ? 40_960L : 65_536L;
    }

    internal static long ResolveAvailableVramBytes(Hardware hardware)
    {
        if (hardware.VramBytes > 0) { return hardware.VramBytes; }
        var isMetal = hardware.Accelerators?.Contains(Accelerator.Metal) == true;
        return isMetal && hardware.RamBytes > 0 ? (long)(hardware.RamBytes * 0.75) : 0L;
    }

    private static (int Min, int Max) EstimateThroughput(bool fitsPureVram, bool requiresCpuMoe, bool isSparseMoe, long weightsBytes)
    {
        if (fitsPureVram)
        {
            return isSparseMoe ? (175, 240) : weightsBytes <= 2L * GiB ? (220, 320) : (105, 145);
        }

        return requiresCpuMoe ? (30, 45) : (12, 25);
    }

    private static string BuildSummary(
        bool fitsPureVram,
        bool requiresCpuMoe,
        long weightsBytes,
        long kvAndScratch,
        long reserve,
        long totalRequired,
        long vramBytes,
        int tokMin,
        int tokMax)
    {
        if (fitsPureVram)
        {
            return $"100% Pure-VRAM fit ({FormatGiB(weightsBytes)} weights + {FormatGiB(kvAndScratch)} q8_0 KV + {FormatGiB(reserve)} OS/Voice reserve = {FormatGiB(totalRequired)} <= {FormatGiB(vramBytes)} VRAM; ~{tokMin}-{tokMax} tok/s, 0 MB Graph B VRAM impact).";
        }

        return requiresCpuMoe
            ? $"Exceeds Pure-VRAM budget ({FormatGiB(totalRequired)} > {FormatGiB(vramBytes)} VRAM); requires --cpu-moe DDR5 expert offload (~{tokMin}-{tokMax} tok/s)."
            : $"Exceeds Pure-VRAM budget ({FormatGiB(totalRequired)} > {FormatGiB(vramBytes)} VRAM); dense PCIe spill would throttle to ~{tokMin}-{tokMax} tok/s.";
    }

    private static string FormatGiB(long bytes)
        => string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)GiB:F2} GiB");
}

public static class HardwareReadinessTierEvaluator
{
    private const long GiB = 1024L * 1024L * 1024L;

    public static HardwareReadinessTierSummary EvaluateHardware(Hardware hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        var isMetal = hardware.Accelerators?.Contains(Accelerator.Metal) == true;
        var vram = LlamaCppVramFitCalculator.ResolveAvailableVramBytes(hardware);
        if ((isMetal && hardware.RamBytes >= 48L * GiB) || (!isMetal && vram >= 32L * GiB))
        {
            return new("Local Heavy", KnownModels.MuseGlimmer15.Id.Value, Fit.Good, 1_048_576, "32 GB+ VRAM / 48 GB+ unified memory � Full 1M local flagship ready.");
        }

        if ((isMetal && hardware.RamBytes >= 32L * GiB) || (!isMetal && vram >= 24L * GiB))
        {
            return new("Hybrid", KnownModels.MuseGlimmer15.Id.Value, Fit.Good, 524_288, "24 GB VRAM / 32 GB unified memory � 256K�512K q8_0 KV fit; cloud optional for 1M.");
        }

        if ((isMetal && hardware.RamBytes >= 16L * GiB) || (!isMetal && vram >= 12L * GiB))
        {
            return new("Hybrid", KnownModels.Qwen25Coder14BUncensored.Id.Value, Fit.Good, 32_768, "12�16 GB VRAM � 14B�15B local models fit cleanly; 30B runs with CPU spill.");
        }

        var smallFit = FitRule.Of(KnownModels.Qwen35, hardware);
        return new("Cloud Offload", KnownModels.Qwen35.Id.Value, smallFit, 16_384, "Low VRAM / thin-client profile � Route heavy tasks to Cloud or CLI subscription.");
    }

    public static Fit EvaluateModelFit(ModelCard card, Hardware hardware)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(hardware);
        if (!string.Equals(card.Id.Value, KnownModels.MuseGlimmer15.Id.Value, StringComparison.OrdinalIgnoreCase))
        {
            return FitRule.Of(card, hardware);
        }

        var isMetal = hardware.Accelerators?.Contains(Accelerator.Metal) == true;
        var vram = LlamaCppVramFitCalculator.ResolveAvailableVramBytes(hardware);
        if ((isMetal && hardware.RamBytes >= 32L * GiB) || (!isMetal && vram >= 24L * GiB)) { return Fit.Good; }
        if ((isMetal && hardware.RamBytes >= 16L * GiB) || (!isMetal && vram >= 12L * GiB)) { return Fit.Slow; }
        return Fit.WontFit;
    }

    public static int ClampContextForHardware(LlamaCppModelSpec spec, int requestedContextTokens, Hardware hardware)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(hardware);
        var clamped = Math.Clamp(requestedContextTokens, 512, Math.Max(512, spec.MaxContextTokens));
        if (!spec.UsesHybridGlobalAttention) { return clamped; }

        var isMetal = hardware.Accelerators?.Contains(Accelerator.Metal) == true;
        var vram = LlamaCppVramFitCalculator.ResolveAvailableVramBytes(hardware);
        if ((isMetal && hardware.RamBytes >= 48L * GiB) || (!isMetal && vram >= 32L * GiB)) { return clamped; }
        if ((isMetal && hardware.RamBytes >= 32L * GiB) || (!isMetal && vram >= 24L * GiB))
        {
            var verdict512 = LlamaCppVramFitCalculator.Evaluate(spec, Math.Min(clamped, 524_288), hardware);
            return verdict512.FitsPureVram ? Math.Min(clamped, 524_288) : Math.Min(clamped, 262_144);
        }

        return Math.Min(clamped, 32_768);
    }
}
