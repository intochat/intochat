using System.Text.Json;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;
using IntoChat.OS.Modules.Devices.Voice;
using IntoChat.OS.Tests.Support.Fakes.Devices;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Models;

public sealed class LocalModelReadinessProbeFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const long GiB = 1024L * 1024L * 1024L;

    [Fact]
    public async Task ComputesVramFitAndReadyLocalStackWhenAllModelsAndVadArePresent()
    {
        var llamaCpp = new FakeLocalRuntime(RuntimeId.LlamaCpp)
            .WithInstalled(KnownModels.Qwen25Coder14BUncensored);
        var ollama = new FakeLocalRuntime(RuntimeId.Ollama)
            .WithInstalled(KnownModels.EmbeddingGemma);
        var foundry = new FakeLocalRuntime(RuntimeId.FoundryLocal)
            .WithInstalled(KnownModels.WhisperLargeV3Turbo);
        var sherpa = new FakeLocalRuntime(RuntimeId.SherpaOnnx)
            .WithInstalled(KnownModels.Kokoro82M);

        var probe = new LocalModelReadinessProbe(
            [llamaCpp, ollama, foundry, sherpa],
            new StubHardwareProbe(new Hardware(64L * GiB, 16L * GiB, [Accelerator.Cuda])),
            new StubVad(ready: true));

        var snapshot = await probe.ProbeAsync(Ct);

        Assert.True(snapshot.ChatReady);
        Assert.True(snapshot.CompassReady);
        Assert.True(snapshot.HearReady);
        Assert.True(snapshot.SpeakReady);
        Assert.True(snapshot.VadReady);
        Assert.Equal(KnownModels.Qwen25Coder14BUncensored.Id.Value, snapshot.ActiveChatModelId);
        Assert.Equal(KnownModels.EmbeddingGemma.Id.Value, snapshot.ActiveCompassModelId);
        Assert.Equal(KnownModels.WhisperLargeV3Turbo.Id.Value, snapshot.ActiveHearModelId);
        Assert.Equal(KnownModels.Kokoro82M.Id.Value, snapshot.ActiveSpeakModelId);
        Assert.True(snapshot.VramFitReport.FitsPureVram);
        Assert.Equal(KnownModels.Qwen25Coder14BUncensored.Id.Value, snapshot.VramFitReport.RecommendedChatModelId);
        Assert.Empty(snapshot.MissingOrUnhealthy);
    }

    [Fact]
    public async Task RecommendsQwen35FallbackAndReportsMissingCapabilitiesOnLowVramHost()
    {
        var ollama = new FakeLocalRuntime(RuntimeId.Ollama)
            .WithInstalled(KnownModels.Qwen35);

        var probe = new LocalModelReadinessProbe(
            [ollama],
            new StubHardwareProbe(new Hardware(16L * GiB, 8L * GiB, [Accelerator.Cuda])),
            new StubVad(ready: false));

        var snapshot = await probe.ProbeAsync(Ct);

        Assert.True(snapshot.ChatReady);
        Assert.Equal(KnownModels.Qwen35.Id.Value, snapshot.ActiveChatModelId);
        Assert.False(snapshot.CompassReady);
        Assert.False(snapshot.HearReady);
        Assert.False(snapshot.SpeakReady);
        Assert.False(snapshot.VadReady);
        Assert.False(snapshot.VramFitReport.FitsPureVram);
        Assert.Equal(KnownModels.Qwen35.Id.Value, snapshot.VramFitReport.RecommendedChatModelId);
        Assert.Contains(snapshot.MissingOrUnhealthy, static m => m.Contains("embeddinggemma", StringComparison.Ordinal));
        Assert.Contains(snapshot.MissingOrUnhealthy, static m => m.Contains("kokoro-82m", StringComparison.Ordinal));
        Assert.Contains(snapshot.MissingOrUnhealthy, static m => m.Contains("silero_vad_v5.onnx", StringComparison.Ordinal));
    }

    [Fact]
    public void KokoroSpeechClient_IsVoicePipelineReady_DetectsKokoroAndSileroVadOnDisk()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "intochat-sherpa-ready-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);
        try
        {
            Assert.False(KokoroSpeechClient.IsVoicePipelineReady(tempRoot, out var speakBefore, out var vadBefore));
            Assert.False(speakBefore);
            Assert.False(vadBefore);

            var kokoroDir = Path.Combine(tempRoot, SherpaModels.KokoroDirectoryName);
            Directory.CreateDirectory(kokoroDir);
            File.WriteAllBytes(Path.Combine(kokoroDir, SherpaModels.KokoroModelFileName), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(tempRoot, SherpaModels.VadFileName), [4, 5, 6]);

            Assert.True(KokoroSpeechClient.IsVoicePipelineReady(tempRoot, out var speakAfter, out var vadAfter));
            Assert.True(speakAfter);
            Assert.True(vadAfter);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task EnsureLocalModelsBootstrap_CheckJsonEmitsValidSnapshotAndNonZeroWhenMissing()
    {
        var tempHome = Path.Combine(Path.GetTempPath(), "intochat-ensure-models-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempHome);
        try
        {
            using var writer = new StringWriter();
            var exitCode = await LocalModelReadinessBootstrap.RunAsync(
                ["--check", "--json", "--home", tempHome],
                writer,
                Ct);

            Assert.Equal(1, exitCode);
            var json = writer.ToString().Trim();
            var snapshot = JsonSerializer.Deserialize(json, AiContractsJson.Default.LocalModelReadinessSnapshot);
            Assert.NotNull(snapshot);
            Assert.False(snapshot.ChatReady);
            Assert.False(snapshot.SpeakReady);
            Assert.False(snapshot.VadReady);
            Assert.NotNull(snapshot.VramFitReport);
            Assert.NotEmpty(snapshot.VramFitReport.RecommendedChatModelId);
            Assert.NotEmpty(snapshot.MissingOrUnhealthy);
        }
        finally
        {
            if (Directory.Exists(tempHome))
            {
                Directory.Delete(tempHome, recursive: true);
            }
        }
    }

    private sealed class StubHardwareProbe(Hardware hardware) : IHardwareProbe
    {
        public Hardware Read() => hardware;
        public void ReportNpu() { }
    }

    private sealed class StubVad(bool ready) : IVoiceActivityDetector
    {
        public bool Ready => ready;
        public IVoiceActivity Open(int sampleRate = 16_000) => throw new NotSupportedException();
    }
}
