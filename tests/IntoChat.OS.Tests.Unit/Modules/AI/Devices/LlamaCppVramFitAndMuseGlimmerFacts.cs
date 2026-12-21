using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

namespace IntoChat.OS.Tests.Unit.Modules.Devices;

public sealed class LlamaCppVramFitAndMuseGlimmerFacts
{
    private const long GiB = 1024L * 1024L * 1024L;

    [Fact]
    public void MuseGlimmer15IsRegisteredInKnownModelsAndLlamaCppCatalogWithOneMillionContext()
    {
        var card = KnownModels.Find("muse-glimmer-1.5");
        var byAlias = KnownModels.Find("meta-models/Muse-Glimmer-1.5-30B");

        Assert.NotNull(card);
        Assert.Equal(card, byAlias);
        Assert.Equal(AiProvider.LlamaCpp, card!.Provider);
        Assert.Equal(1_048_576, card.ContextWindowTokens);
        Assert.True(card.Can.HasFlag(Abilities.Vision));
        Assert.True(card.Can.HasFlag(Abilities.Tools));
        Assert.True(card.Can.HasFlag(Abilities.Reasoning));

        Assert.True(LlamaCppModels.Catalog.TryGetValue(card.Id.Value, out var spec));
        Assert.NotNull(spec!.Mmproj);
        Assert.Null(spec.Weights.Sha256);
        Assert.Null(spec.Mmproj!.Sha256);
        Assert.True(spec.UsesHybridGlobalAttention);
        Assert.Equal(13, spec.GlobalAttentionLayers);
        Assert.Equal(52, spec.TotalLayers);
        Assert.Equal(2, spec.KvHeads);
    }

    [Fact]
    public void HybridAttentionKvModelFits24GbAt512KAnd32GbAtFullOneMillionContext()
    {
        var rtx4090 = new Hardware(64 * GiB, 24 * GiB, [Accelerator.Cpu, Accelerator.Cuda]);
        var rtx5090 = new Hardware(64 * GiB, 32 * GiB, [Accelerator.Cpu, Accelerator.Cuda]);
        var rtx4070 = new Hardware(32 * GiB, 12 * GiB, [Accelerator.Cpu, Accelerator.Cuda]);
        var rtx4060 = new Hardware(16 * GiB, 8 * GiB, [Accelerator.Cpu, Accelerator.Cuda]);

        var verdict24Gb = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.MuseGlimmer15, 524_288, rtx4090, SovereignHome.DefaultHostGpuDesktopReserveBytes);
        var verdict32Gb = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.MuseGlimmer15, 1_048_576, rtx5090, SovereignHome.DefaultHostGpuDesktopReserveBytes);
        var verdict12Gb = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.MuseGlimmer15, 32_768, rtx4070, SovereignHome.DefaultHostGpuDesktopReserveBytes);

        Assert.True(verdict24Gb.FitsPureVram);
        Assert.True(verdict32Gb.FitsPureVram);
        Assert.False(verdict12Gb.FitsPureVram);

        Assert.Equal(Fit.Good, HardwareReadinessTierEvaluator.EvaluateModelFit(KnownModels.MuseGlimmer15, rtx4090));
        Assert.Equal(Fit.Good, HardwareReadinessTierEvaluator.EvaluateModelFit(KnownModels.MuseGlimmer15, rtx5090));
        Assert.Equal(Fit.Slow, HardwareReadinessTierEvaluator.EvaluateModelFit(KnownModels.MuseGlimmer15, rtx4070));
        Assert.Equal(Fit.WontFit, HardwareReadinessTierEvaluator.EvaluateModelFit(KnownModels.MuseGlimmer15, rtx4060));
    }

    [Fact]
    public void BuildServerArgumentsClamps24GbContextAndPreserves1MOn32Gb()
    {
        var rtx4090 = new Hardware(64 * GiB, 24 * GiB, [Accelerator.Cpu, Accelerator.Cuda]);
        var rtx5090 = new Hardware(64 * GiB, 32 * GiB, [Accelerator.Cpu, Accelerator.Cuda]);

        var args24 = LlamaCppModels.BuildServerArguments(LlamaCppModels.MuseGlimmer15, "weights.gguf", null, 18080, 1_048_576, rtx4090);
        var args32 = LlamaCppModels.BuildServerArguments(LlamaCppModels.MuseGlimmer15, "weights.gguf", null, 18081, 1_048_576, rtx5090);

        Assert.Equal("524288", args24[Array.IndexOf(args24, "-c") + 1]);
        Assert.Equal("1048576", args32[Array.IndexOf(args32, "-c") + 1]);
        Assert.Contains("q8_0", args24);
    }

    [Fact]
    public void HardwareReadinessTierEvaluatorMatchesAppleSiliconAndDesktopTiers()
    {
        var mac48 = new Hardware(48 * GiB, 48 * GiB, [Accelerator.Cpu, Accelerator.Metal]);
        var mac32 = new Hardware(32 * GiB, 32 * GiB, [Accelerator.Cpu, Accelerator.Metal]);
        var thin8 = new Hardware(16 * GiB, 8 * GiB, [Accelerator.Cpu, Accelerator.Cuda]);

        Assert.Equal("Local Heavy", HardwareReadinessTierEvaluator.EvaluateHardware(mac48).ReadinessTier);
        Assert.Equal(1_048_576, HardwareReadinessTierEvaluator.EvaluateHardware(mac48).RecommendedContextTokens);
        Assert.Equal("Hybrid", HardwareReadinessTierEvaluator.EvaluateHardware(mac32).ReadinessTier);
        Assert.Equal(524_288, HardwareReadinessTierEvaluator.EvaluateHardware(mac32).RecommendedContextTokens);
        Assert.Equal("Cloud Offload", HardwareReadinessTierEvaluator.EvaluateHardware(thin8).ReadinessTier);
    }
}
