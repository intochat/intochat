using System.Globalization;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

internal sealed record LlamaCppVramFitVerdict(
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

internal static class LlamaCppVramFitCalculator
{
    private const long MiB = 1024L * 1024L;
    private const long GiB = 1024L * MiB;
    public const long DefaultDesktopAndVoiceReserveBytes = 4_608L * MiB;

    public static LlamaCppVramFitVerdict Evaluate(
        LlamaCppModelSpec spec,
        int contextWindowTokens,
        Hardware hardware,
        long? osAndVoiceReserveBytes = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(hardware);

        var clampedCtx = Math.Clamp(contextWindowTokens, 2048, 131_072);
        var reserve = osAndVoiceReserveBytes ?? SovereignHome.DefaultHostGpuDesktopReserveBytes;
        var weightsBytes = spec.TotalBytes;
        var kvBytesPerToken = weightsBytes <= 2L * GiB ? 18_432L : weightsBytes <= 11L * GiB ? 40_960L : 65_536L;
        var kvAndScratch = (clampedCtx * kvBytesPerToken) + (384L * MiB);
        var totalRequired = weightsBytes + kvAndScratch + reserve;
        var vramBytes = Math.Max(0L, hardware.VramBytes);

        var fitsPureVram = vramBytes >= totalRequired;
        var requiresCpuMoe = !fitsPureVram && spec.IsSparseMoe && weightsBytes > (long)(vramBytes * 0.85);
        var (tokMin, tokMax) = EstimateThroughput(fitsPureVram, requiresCpuMoe, spec.IsSparseMoe, weightsBytes);
        var summary = BuildSummary(fitsPureVram, requiresCpuMoe, weightsBytes, kvAndScratch, reserve, totalRequired, vramBytes, tokMin, tokMax);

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
