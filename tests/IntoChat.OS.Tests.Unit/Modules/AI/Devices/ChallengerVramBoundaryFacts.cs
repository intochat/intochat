using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Devices;

public sealed class ChallengerVramBoundaryFacts
{
    private const long GiB = 1024L * 1024L * 1024L;

    [Theory]
    [InlineData(8, 1_048_576, false, Fit.WontFit)]
    [InlineData(16, 1_048_576, false, Fit.Slow)]
    [InlineData(24, 524_288, true, Fit.Good)]
    [InlineData(24, 1_048_576, false, Fit.Good)]
    [InlineData(32, 1_048_576, true, Fit.Good)]
    public void MuseGlimmer15_ExactVramBoundaries_EvaluateConsistently(
        int vramGiB, int contextTokens, bool expectedPureVram, Fit expectedFit)
    {
        var hw = new Hardware(64 * GiB, vramGiB * GiB, [Accelerator.Cpu, Accelerator.Cuda]);
        var verdict = LlamaCppVramFitCalculator.Evaluate(
            LlamaCppModels.MuseGlimmer15, contextTokens, hw, LlamaCppVramFitCalculator.DefaultDesktopAndVoiceReserveBytes);
        var fit = HardwareReadinessTierEvaluator.EvaluateModelFit(KnownModels.MuseGlimmer15, hw);

        Assert.Equal(expectedPureVram, verdict.FitsPureVram);
        Assert.Equal(expectedFit, fit);
    }

    [Fact]
    public void DeviceNeuronHelpers_BuildDeviceModels_MatchesHardwareReadinessTierEvaluatorForMuseGlimmer15At8GiB()
    {
        var hw = new Hardware(32 * GiB, 8 * GiB, [Accelerator.Cpu, Accelerator.Cuda]);
        var snapshot = new DeviceNeuronHelpers.RuntimeSnapshot(
            new StubRuntime(),
            new RuntimeStatus(RuntimeId.LlamaCpp, true, "1.0", null),
            [],
            [],
            [KnownModels.MuseGlimmer15]);

        var models = DeviceNeuronHelpers.BuildDeviceModels([snapshot], [], hw);
        var muse = Assert.Single(models);

        Assert.Equal(HardwareReadinessTierEvaluator.EvaluateModelFit(KnownModels.MuseGlimmer15, hw), muse.Fit);
    }

    private sealed class StubRuntime : ILocalRuntime
    {
        public RuntimeId Id => RuntimeId.LlamaCpp;
        public Task<RuntimeStatus> Probe(CancellationToken ct = default) => Task.FromResult(new RuntimeStatus(Id, true, "1.0", null));
        public async IAsyncEnumerable<ModelCard> Catalog([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield return KnownModels.MuseGlimmer15; }
        public async IAsyncEnumerable<ModelCard> Installed([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield break; }
        public Task<IReadOnlyCollection<ModelId>> Loaded(CancellationToken ct = default) => Task.FromResult<IReadOnlyCollection<ModelId>>([]);
        public async IAsyncEnumerable<InstallProgress> Install(ModelId id, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield break; }
        public Task Remove(ModelId id, CancellationToken ct = default) => Task.CompletedTask;
        public Microsoft.Extensions.AI.IChatClient Chat(ModelId id) => throw new NotSupportedException();
    }
}
