using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// RTX 5080 (16 GiB GDDR7, CUDA) context-window scaling facts for
/// <see cref="LlamaCppVramFitCalculator.Evaluate"/>: the q8_0 KV cache must grow linearly with <c>-c</c>
/// so a single-file GGUF stays 100% GPU-resident while Windows WDDM, Flutter UI, the CUDA context and
/// local SherpaOnnx voice keep their dedicated-VRAM reserve, and only a genuinely oversized model
/// (35B MoE) degrades to <c>--cpu-moe</c> DDR5 expert offload.
/// </summary>
public sealed class Rtx5080ContextWindowScalingFacts
{
    private const long MiB = 1024L * 1024L;
    private const long GiB = 1024L * MiB;

    /// <summary>16 GiB GDDR7 dedicated VRAM of an RTX 5080.</summary>
    private const long Rtx5080VramBytes = 16L * GiB;

    /// <summary>Windows WDDM + Flutter UI + CUDA context + local voice headroom (4.5 GiB).</summary>
    private const long DesktopAndVoiceReserveBytes = 4_608L * MiB;

    /// <summary>Fixed CUDA compute scratch added on top of the per-token q8_0 KV cache.</summary>
    private const long CudaScratchBytes = 384L * MiB;

    /// <summary>q8_0 KV bytes per token for the 2-11 GiB weight class (14B-15B GQA).</summary>
    private const long KvBytesPerTokenDense14B = 40_960L;

    private static Hardware Rtx5080 => new(
        RamBytes: 64L * GiB,
        VramBytes: Rtx5080VramBytes,
        Accelerators: [Accelerator.Cuda]);

    [Fact]
    public void Evaluate_DenseFourteenBCoderOnSixteenGiBCuda_GrowsQ8KvLinearlyAndStaysFullyVramResidentAt8192_16384_32768()
    {
        var spec = LlamaCppModels.Qwen25Coder14BUncensored;

        var at8192 = LlamaCppVramFitCalculator.Evaluate(spec, 8_192, Rtx5080, DesktopAndVoiceReserveBytes);
        var at16384 = LlamaCppVramFitCalculator.Evaluate(spec, 16_384, Rtx5080, DesktopAndVoiceReserveBytes);
        var at32768 = LlamaCppVramFitCalculator.Evaluate(spec, 32_768, Rtx5080, DesktopAndVoiceReserveBytes);

        Assert.Equal(8_988_110_720L, at8192.WeightsBytes);
        Assert.Equal(Rtx5080VramBytes, at8192.AvailableVramBytes);
        Assert.Equal(DesktopAndVoiceReserveBytes, at8192.OsAndVoiceReserveBytes);
        Assert.Equal(spec.Id, at8192.ModelId);

        // q8_0 KV + fixed CUDA scratch: doubling the context doubles only the KV term.
        Assert.Equal((8_192L * KvBytesPerTokenDense14B) + CudaScratchBytes, at8192.EstimatedKvCacheBytes);
        Assert.Equal((16_384L * KvBytesPerTokenDense14B) + CudaScratchBytes, at16384.EstimatedKvCacheBytes);
        Assert.Equal((32_768L * KvBytesPerTokenDense14B) + CudaScratchBytes, at32768.EstimatedKvCacheBytes);
        Assert.Equal((2L * at8192.EstimatedKvCacheBytes) - CudaScratchBytes, at16384.EstimatedKvCacheBytes);
        Assert.Equal((4L * at8192.EstimatedKvCacheBytes) - (3L * CudaScratchBytes), at32768.EstimatedKvCacheBytes);

        Assert.True(at8192.TotalRequiredVramBytes < at16384.TotalRequiredVramBytes);
        Assert.True(at16384.TotalRequiredVramBytes < at32768.TotalRequiredVramBytes);
        Assert.True(at32768.TotalRequiredVramBytes <= Rtx5080VramBytes, at32768.Summary);

        foreach (var verdict in new[] { at8192, at16384, at32768 })
        {
            Assert.Equal(verdict.WeightsBytes + verdict.EstimatedKvCacheBytes + verdict.OsAndVoiceReserveBytes, verdict.TotalRequiredVramBytes);
            Assert.True(verdict.FitsPureVram, verdict.Summary);
            Assert.False(verdict.RequiresCpuMoeOffload, verdict.Summary);
            Assert.Equal(105, verdict.EstimatedTokensPerSecondMin);
            Assert.Equal(145, verdict.EstimatedTokensPerSecondMax);
            Assert.Contains("100% Pure-VRAM fit", verdict.Summary, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Evaluate_TenGiBDenseGgufOnSixteenGiBCuda_CrossesThePureVramCeilingBetween16384And32768Tokens()
    {
        var spec = new LlamaCppModelSpec(
            Id: KnownModels.Lfm317BUncensored.Id,
            Weights: new LlamaCppAssetFile(
                "synthetic-dense-10gib.Q4_K_M.gguf",
                new Uri("https://example.invalid/synthetic-dense-10gib.Q4_K_M.gguf"),
                10L * GiB,
                new string('a', 64)),
            Mmproj: null,
            IsSparseMoe: false,
            UsesLazyMmap: false);

        var at8192 = LlamaCppVramFitCalculator.Evaluate(spec, 8_192, Rtx5080, DesktopAndVoiceReserveBytes);
        var at16384 = LlamaCppVramFitCalculator.Evaluate(spec, 16_384, Rtx5080, DesktopAndVoiceReserveBytes);
        var at32768 = LlamaCppVramFitCalculator.Evaluate(spec, 32_768, Rtx5080, DesktopAndVoiceReserveBytes);

        Assert.Equal(10L * GiB, at8192.WeightsBytes);
        Assert.True(at8192.FitsPureVram, at8192.Summary);
        Assert.True(at16384.FitsPureVram, at16384.Summary);
        Assert.False(at32768.FitsPureVram, at32768.Summary);

        // Dense weights never take --cpu-moe: exceeding VRAM is a PCIe spill, not a DDR5 expert offload.
        Assert.False(at32768.RequiresCpuMoeOffload, at32768.Summary);
        Assert.Equal(12, at32768.EstimatedTokensPerSecondMin);
        Assert.Equal(25, at32768.EstimatedTokensPerSecondMax);
        Assert.Contains("dense PCIe spill", at32768.Summary, StringComparison.Ordinal);
        Assert.Equal(134_217_728L, at32768.TotalRequiredVramBytes - Rtx5080VramBytes);
    }

    [Fact]
    public void Evaluate_ThirtyFiveBSparseMoeOnSixteenGiBCuda_RequiresCpuMoeDdr5ExpertOffloadAtEveryContextWindow()
    {
        var spec = LlamaCppModels.Qwen435BA3BUncensored;

        var at8192 = LlamaCppVramFitCalculator.Evaluate(spec, 8_192, Rtx5080, DesktopAndVoiceReserveBytes);
        var at32768 = LlamaCppVramFitCalculator.Evaluate(spec, 32_768, Rtx5080, DesktopAndVoiceReserveBytes);

        Assert.Equal(36_329_503_168L, at8192.WeightsBytes);

        foreach (var verdict in new[] { at8192, at32768 })
        {
            Assert.False(verdict.FitsPureVram, verdict.Summary);
            Assert.True(verdict.RequiresCpuMoeOffload, verdict.Summary);
            Assert.Equal(30, verdict.EstimatedTokensPerSecondMin);
            Assert.Equal(45, verdict.EstimatedTokensPerSecondMax);
            Assert.Contains("--cpu-moe", verdict.Summary, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Evaluate_ClampsRequestedContextWindowIntoSupported2048To131072Band()
    {
        var spec = LlamaCppModels.Qwen25Coder14BUncensored;

        var belowFloor = LlamaCppVramFitCalculator.Evaluate(spec, 512, Rtx5080, DesktopAndVoiceReserveBytes);
        var atFloor = LlamaCppVramFitCalculator.Evaluate(spec, 2_048, Rtx5080, DesktopAndVoiceReserveBytes);
        Assert.Equal(atFloor.EstimatedKvCacheBytes, belowFloor.EstimatedKvCacheBytes);
        Assert.Equal((2_048L * KvBytesPerTokenDense14B) + CudaScratchBytes, atFloor.EstimatedKvCacheBytes);

        var aboveCeiling = LlamaCppVramFitCalculator.Evaluate(spec, 200_000, Rtx5080, DesktopAndVoiceReserveBytes);
        var atCeiling = LlamaCppVramFitCalculator.Evaluate(spec, 131_072, Rtx5080, DesktopAndVoiceReserveBytes);
        Assert.Equal(atCeiling.EstimatedKvCacheBytes, aboveCeiling.EstimatedKvCacheBytes);
        Assert.Equal((131_072L * KvBytesPerTokenDense14B) + CudaScratchBytes, atCeiling.EstimatedKvCacheBytes);
        Assert.False(atCeiling.FitsPureVram, atCeiling.Summary);
    }

    [Fact]
    public void Evaluate_WithoutExplicitReserve_AppliesHostDesktopAndVoiceHeadroomAndGuardsNullArguments()
    {
        var verdict = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.Qwen25Coder14BUncensored, 16_384, Rtx5080);

        Assert.Equal(SovereignHome.DefaultHostGpuDesktopReserveBytes, verdict.OsAndVoiceReserveBytes);
        Assert.True(verdict.OsAndVoiceReserveBytes > 0);
        Assert.Equal(
            verdict.WeightsBytes + verdict.EstimatedKvCacheBytes + verdict.OsAndVoiceReserveBytes,
            verdict.TotalRequiredVramBytes);

        Assert.Throws<ArgumentNullException>(() => { _ = LlamaCppVramFitCalculator.Evaluate(null!, 16_384, Rtx5080); });
        Assert.Throws<ArgumentNullException>(() => { _ = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.Qwen25Coder14BUncensored, 16_384, null!); });
    }
}
