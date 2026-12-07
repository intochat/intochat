using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Devices;

internal static class FitRule
{
    private const double WeightOverheadFactor = 1.2;
    private const double RuntimeOverheadBytes = 512d * 1024d * 1024d;
    private const double MetalGpuShare = 0.75;
    private const double RamReserveBytes = 4d * 1024d * 1024d * 1024d;
    private const double CpuOffloadShare = 0.8;

    // Sparse MoE models with CPU expert / mmap PLE offload (e.g. Qwen4-35B-A3B, MiniCPM5-15B-A2.5B)
    // pin attention + KV cache + router (~35% of weights) on GPU while keeping routed experts in DDR5 RAM.
    private const double SparseMoeActiveGpuRatio = 0.35;

    public static Fit Of(ModelCard card, Hardware hardware)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(hardware);

        var fit = Of(card.Bytes, hardware);
        if (fit != Fit.Slow || card.Bytes is not { } modelBytes || modelBytes <= 0 || !IsSparseMoeModel(card.Id.Value))
        {
            return fit;
        }

        var accelerators = hardware.Accelerators ?? [];
        var hasDiscreteGpu = accelerators.Contains(Accelerator.Cuda)
            || accelerators.Contains(Accelerator.DirectML)
            || hardware.VramBytes >= 1024L * 1024L * 1024L;
        if (!hasDiscreteGpu)
        {
            return fit;
        }

        var activeGpuNeed = (modelBytes * SparseMoeActiveGpuRatio) + RuntimeOverheadBytes;
        var totalRamNeed = (modelBytes * 1.05) + RuntimeOverheadBytes;
        var usableRam = Math.Max(0d, hardware.RamBytes - RamReserveBytes) * CpuOffloadShare;
        return activeGpuNeed <= hardware.VramBytes && totalRamNeed <= hardware.VramBytes + usableRam
            ? Fit.Good
            : fit;
    }

    public static Fit Of(long? bytes, Hardware hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        if (bytes is not { } modelBytes || modelBytes <= 0)
        {
            return Fit.Slow;
        }

        var need = (modelBytes * WeightOverheadFactor) + RuntimeOverheadBytes;
        var accelerators = hardware.Accelerators ?? [];
        var hasMetal = accelerators.Contains(Accelerator.Metal);
        var hasDiscreteGpu = accelerators.Contains(Accelerator.Cuda)
            || accelerators.Contains(Accelerator.DirectML)
            || hardware.VramBytes >= 1024L * 1024L * 1024L;

        var gpu = hasMetal
            ? hardware.RamBytes * MetalGpuShare
            : hasDiscreteGpu ? hardware.VramBytes : 0d;

        if (need <= gpu)
        {
            return Fit.Good;
        }

        var usableRam = Math.Max(0d, hardware.RamBytes - RamReserveBytes) * CpuOffloadShare;
        return need <= gpu + usableRam ? Fit.Slow : Fit.WontFit;
    }

    internal static bool IsSparseMoeModel(string modelId)
        => !string.IsNullOrWhiteSpace(modelId)
            && (modelId.Contains("-a3b", StringComparison.OrdinalIgnoreCase)
                || modelId.Contains("-a2.5b", StringComparison.OrdinalIgnoreCase)
                || modelId.Contains("-a2b", StringComparison.OrdinalIgnoreCase)
                || modelId.Contains("-a4b", StringComparison.OrdinalIgnoreCase)
                || modelId.Contains("-moe", StringComparison.OrdinalIgnoreCase));
}
