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

/// <summary>
/// Deterministic Pure-VRAM fit &amp; throughput calculator for single-file GGUF local uncensored models.
/// Ensures 100% GPU-resident execution (<c>-ngl 999</c>, zero <c>--cpu-moe</c> / WDDM shared-RAM spill) alongside
/// Windows desktop compositing, local SherpaOnnx voice, and CPU-resident Graph B (<c>graphb.csr</c> + <c>vectors.slab</c>).
/// </summary>
internal static class LlamaCppVramFitCalculator
{
    private const long MiB = 1024L * 1024L;
    private const long GiB = 1024L * MiB;

    // Conservative Windows WDDM + Flutter UI + CUDA context + local voice headroom so WDDM never spills layers to PCIe DDR5.
    public const long DefaultDesktopAndVoiceReserveBytes = 4_608L * MiB; // 4.5 GiB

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

        // q8_0 KV cache + CUDA compute scratch estimate scaled by model weight class and context window.
        var kvBytesPerToken = weightsBytes switch
        {
            <= 2L * GiB => 18_432L,   // ~1.7B GQA q8_0
            <= 11L * GiB => 40_960L,  // ~14B-15B GQA q8_0 (~1.28 GiB @ 32k)
            _ => 65_536L,             // ~35B MoE q8_0 (~2.0 GiB @ 32k)
        };
        var cudaScratchBytes = 384L * MiB;
        var kvAndScratch = (clampedCtx * kvBytesPerToken) + cudaScratchBytes;
        var totalRequired = weightsBytes + kvAndScratch + reserve;
        var vramBytes = Math.Max(0L, hardware.VramBytes);

        var fitsPureVram = vramBytes >= totalRequired;
        var requiresCpuMoe = !fitsPureVram && spec.IsSparseMoe && weightsBytes > (long)(vramBytes * 0.85);

        int tokMin;
        int tokMax;
        if (fitsPureVram)
        {
            if (spec.IsSparseMoe)
            {
                // 100% VRAM MoE (e.g. MiniCPM5-15B-A2.5B active 2.5B on GDDR7 960 GB/s): ~180-240 tok/s!
                tokMin = 175;
                tokMax = 240;
            }
            else if (weightsBytes <= 2L * GiB)
            {
                tokMin = 220;
                tokMax = 320;
            }
            else
            {
                // 100% VRAM 14B dense Q4_K_M (~8.37 GiB on GDDR7 960 GB/s): ~105-145 tok/s!
                tokMin = 105;
                tokMax = 145;
            }
        }
        else if (requiresCpuMoe)
        {
            // --cpu-moe over dual-channel DDR5 (~75-85 GB/s): drops to ~30-45 tok/s.
            tokMin = 30;
            tokMax = 45;
        }
        else
        {
            // Partial dense spill over PCIe / CPU: severe slowdown (~12-25 tok/s).
            tokMin = 12;
            tokMax = 25;
        }

        var summary = fitsPureVram
            ? $"100% Pure-VRAM fit ({FormatGiB(weightsBytes)} weights + {FormatGiB(kvAndScratch)} q8_0 KV + {FormatGiB(reserve)} OS/Voice reserve = {FormatGiB(totalRequired)} <= {FormatGiB(vramBytes)} VRAM; ~{tokMin}-{tokMax} tok/s, 0 MB Graph B VRAM impact)."
            : requiresCpuMoe
                ? $"Exceeds Pure-VRAM budget ({FormatGiB(totalRequired)} > {FormatGiB(vramBytes)} VRAM); requires --cpu-moe DDR5 expert offload (~{tokMin}-{tokMax} tok/s)."
                : $"Exceeds Pure-VRAM budget ({FormatGiB(totalRequired)} > {FormatGiB(vramBytes)} VRAM); dense PCIe spill would throttle to ~{tokMin}-{tokMax} tok/s.";

        return new LlamaCppVramFitVerdict(
            spec.Id,
            weightsBytes,
            kvAndScratch,
            reserve,
            totalRequired,
            vramBytes,
            fitsPureVram,
            requiresCpuMoe,
            tokMin,
            tokMax,
            summary);
    }

    /// <summary>
    /// Picks the strongest uncensored single-file GGUF from <see cref="LlamaCppModels.Catalog"/> that fits 100% inside
    /// dedicated GPU VRAM with zero RAM weight offload, preferring fast active-parameter MoE / Coder specs.
    /// </summary>
    public static LlamaCppVramFitVerdict? RecommendBestPureVramUncensored(
        Hardware hardware,
        int contextWindowTokens = 16_384,
        bool preferHighThroughputMoe = true)
    {
        ArgumentNullException.ThrowIfNull(hardware);

        LlamaCppModelSpec[] ordered = preferHighThroughputMoe
            ?
            [
                LlamaCppModels.Qwen435BA3BUncensored,
                LlamaCppModels.MiniCpm515BA25BUncensored,
                LlamaCppModels.Qwen25Coder14BUncensored,
                LlamaCppModels.Lfm317BUncensored,
            ]
            :
            [
                LlamaCppModels.Qwen435BA3BUncensored,
                LlamaCppModels.Qwen25Coder14BUncensored,
                LlamaCppModels.MiniCpm515BA25BUncensored,
                LlamaCppModels.Lfm317BUncensored,
            ];

        foreach (var spec in ordered)
        {
            var verdict = Evaluate(spec, contextWindowTokens, hardware);
            if (verdict.FitsPureVram)
            {
                return verdict;
            }
        }

        return null;
    }

    private static string FormatGiB(long bytes)
        => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bytes / (double)GiB:F2} GiB");
}
