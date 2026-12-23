using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Prompts;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Devices.Runtimes.LlamaCpp;

namespace IntoChat.Tests.Unit.Modules.Workspace;

/// <summary>
/// Focused bounded-context unit tests for <see cref="LlamaCppVramFitCalculator"/> and owner seat least-privilege contracts.
/// </summary>
public sealed class InoWorkbenchFigCraftAndVramFitFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task VramFitCalculator_AndOwnerSeatPolicy_Guarantee100PercentPureVramOn16GbRtx5080AndLeastPrivilegeBaseline()
    {
        var rtx5080 = new Hardware(
            RamBytes: 64L * 1024 * 1024 * 1024,
            VramBytes: 16_303L * 1024 * 1024,
            Accelerators: [Accelerator.Cuda]);

        var qwen35bVerdict = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.Qwen435BA3BUncensored, 32_768, rtx5080);
        Assert.False(qwen35bVerdict.FitsPureVram);
        Assert.True(qwen35bVerdict.RequiresCpuMoeOffload);
        var args35b = LlamaCppModels.BuildServerArguments(LlamaCppModels.Qwen435BA3BUncensored, "qwen35b.gguf", null, 8081, 32_768, rtx5080);
        Assert.Contains("--cpu-moe", args35b);

        var recommended = LlamaCppVramFitCalculator.RecommendBestPureVramUncensored(rtx5080, contextWindowTokens: 16_384, preferHighThroughputMoe: true);
        Assert.NotNull(recommended);
        Assert.Equal(KnownModels.MiniCpm515BA25BUncensored.Id, recommended!.ModelId);
        Assert.True(recommended.FitsPureVram);
        Assert.False(recommended.RequiresCpuMoeOffload);
        Assert.True(recommended.EstimatedTokensPerSecondMax >= 200);

        var args15b = LlamaCppModels.BuildServerArguments(LlamaCppModels.MiniCpm515BA25BUncensored, "minicpm5.gguf", null, 8082, 16_384, rtx5080);
        Assert.DoesNotContain("--cpu-moe", args15b);
        Assert.Contains("-ngl", args15b);

        var coder14b = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.Qwen25Coder14BUncensored, 16_384, rtx5080);
        Assert.True(coder14b.FitsPureVram);
        Assert.False(coder14b.RequiresCpuMoeOffload);

        Assert.True(AIProfile.SovereignJarvis.HasDevice);
        Assert.True(AIProfile.SovereignJarvis.HasCloud);
        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.SovereignJarvis.Roles[(Where.Device, ModelRole.Chat)]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.SovereignJarvis.Roles[(Where.Device, ModelRole.Think)]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.SovereignJarvis.Roles[(Where.Device, ModelRole.Fast)]);
        Assert.Equal(KnownModels.DeepSeekV41Flash, AIProfile.SovereignJarvis.Roles[(Where.Cloud, ModelRole.Chat)]);
        Assert.Equal(KnownModels.WhisperSmall, AIProfile.SovereignJarvis.Roles[(Where.Device, ModelRole.Hear)]);
        Assert.Equal(KnownModels.Kokoro82M, AIProfile.SovereignJarvis.Roles[(Where.Device, ModelRole.Speak)]);

        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.Local.Roles[(Where.Device, ModelRole.Chat)]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.Local.Roles[(Where.Device, ModelRole.Think)]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.Local.Roles[(Where.Device, ModelRole.Fast)]);
        Assert.Equal(KnownModels.WhisperLargeV3Turbo, AIProfile.Local.Roles[(Where.Device, ModelRole.Hear)]);
        Assert.Equal(KnownModels.Kokoro82M, AIProfile.Local.Roles[(Where.Device, ModelRole.Speak)]);
        Assert.Equal(KnownModels.EmbeddingGemma, AIProfile.Local.Roles[(Where.Device, ModelRole.Embed)]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B.Id, ModelPreset.LocalSelfHosted.Roles[ModelRole.Chat]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B.Id, ModelPreset.LocalSelfHosted.Roles[ModelRole.Think]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B.Id, ModelPreset.LocalSelfHosted.Roles[ModelRole.Fast]);
        Assert.Equal(AiProvider.Ollama, ModelPreset.LocalSelfHosted.PrimaryProvider);
        Assert.Equal(KnownModels.Kokoro82M.Id, ModelPreset.LocalSelfHosted.Roles[ModelRole.Speak]);

        var inoDef = InoAssistantDefinition.For(settings: null);
        Assert.NotNull(inoDef);
        Assert.Null(typeof(IntoChat.Modules.AI.Agents.AgentDefinition).GetProperty("Contracts"));
        var agentContracts = (await AgentSurfaceProbe.OwnerAgentContractsAsync(ct: Ct)).Select(static type => type.FullName!).ToArray();
        Assert.Contains(typeof(IResonanceField).FullName!, agentContracts);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return Environment.CurrentDirectory;
    }
}
