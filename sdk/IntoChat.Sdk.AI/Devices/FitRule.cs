using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Sdk.AI.Devices;

internal static class FitRule
{
    private const double WeightOverheadFactor = 1.2;
    private const double RuntimeOverheadBytes = 512d * 1024d * 1024d;
    private const double MetalGpuShare = 0.75;
    private const double DesktopRamReserveBytes = 4d * 1024d * 1024d * 1024d;
    private const double ConstrainedPhoneRamReserveBytes = 3d * 1024d * 1024d * 1024d;
    private const long ConstrainedPhoneRamThresholdBytes = 16L * 1024L * 1024L * 1024L;
    private const double CpuOffloadShare = 0.8;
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
        var usableRam = Math.Max(0d, hardware.RamBytes - DesktopRamReserveBytes) * CpuOffloadShare;
        return activeGpuNeed <= hardware.VramBytes && totalRamNeed <= hardware.VramBytes + usableRam
            ? Fit.Good
            : fit;
    }

    public static Fit Of(long? bytes, Hardware hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        if (bytes is not { } modelBytes || modelBytes <= 0) { return Fit.Slow; }

        var need = (modelBytes * WeightOverheadFactor) + RuntimeOverheadBytes;
        var accelerators = hardware.Accelerators ?? [];
        if (IsUnifiedMemoryArm64PhoneProfile(hardware))
        {
            return EvaluateArm64PhoneFit(need, hardware, accelerators);
        }

        var gpu = ResolveGpuBudget(accelerators, hardware);
        if (need <= gpu) { return Fit.Good; }

        var usableRam = Math.Max(0d, hardware.RamBytes - DesktopRamReserveBytes) * CpuOffloadShare;
        return need <= gpu + usableRam ? Fit.Slow : Fit.WontFit;
    }

    private static Fit EvaluateArm64PhoneFit(double need, Hardware hardware, IReadOnlyList<Accelerator> accelerators)
    {
        var maxSafeMobileModelPool = Math.Max(0d, hardware.RamBytes - ConstrainedPhoneRamReserveBytes);
        if (need > maxSafeMobileModelPool) { return Fit.WontFit; }
        return accelerators.Contains(Accelerator.Vulkan) || accelerators.Contains(Accelerator.Npu) ? Fit.Good : Fit.Slow;
    }

    private static double ResolveGpuBudget(IReadOnlyList<Accelerator> accelerators, Hardware hardware)
    {
        var hasMetal = accelerators.Contains(Accelerator.Metal);
        var hasDiscreteGpu = accelerators.Contains(Accelerator.Cuda)
            || accelerators.Contains(Accelerator.DirectML)
            || (!hasMetal && !IsUnifiedMemoryArm64PhoneProfile(hardware) && hardware.VramBytes >= 1024L * 1024L * 1024L);
        return hasMetal ? hardware.RamBytes * MetalGpuShare : hasDiscreteGpu ? hardware.VramBytes : 0d;
    }

    internal static bool IsUnifiedMemoryArm64PhoneProfile(Hardware hardware)
    {
        var accs = hardware.Accelerators ?? [];
        var noDesktopDiscrete = !accs.Contains(Accelerator.Cuda)
            && !accs.Contains(Accelerator.DirectML)
            && !accs.Contains(Accelerator.Metal);
        var isUnified75 = hardware.RamBytes > 0
            && hardware.RamBytes <= ConstrainedPhoneRamThresholdBytes
            && Math.Abs(hardware.VramBytes - (hardware.RamBytes * 3 / 4)) <= 64L * 1024 * 1024;
        return noDesktopDiscrete && isUnified75;
    }

    internal static bool IsSparseMoeModel(string modelId)
        => !string.IsNullOrWhiteSpace(modelId)
            && (modelId.Contains("-a3b", StringComparison.OrdinalIgnoreCase)
                || modelId.Contains("-a2.5b", StringComparison.OrdinalIgnoreCase)
                || modelId.Contains("-a2b", StringComparison.OrdinalIgnoreCase)
                || modelId.Contains("-a4b", StringComparison.OrdinalIgnoreCase)
                || modelId.Contains("-moe", StringComparison.OrdinalIgnoreCase));
}
