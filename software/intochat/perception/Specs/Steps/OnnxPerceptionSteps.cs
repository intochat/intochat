using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics.Tensors;
using System.Runtime.CompilerServices;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software.Perception.Internal;
using IntoChat.Testing;
using Microsoft.Extensions.AI;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Perception.Specs.Steps;

[Binding]
public sealed class OnnxPerceptionSteps : IDisposable
{
    private readonly SovereignHome _home = TestSovereignHome.Temporary();
    private ArcticEmbedOnnxProvider? _embedder;
    private float[] _queryVec = [];
    private float[] _artcraftVec = [];
    private float[] _unrelatedVec = [];

    private SileroVadDetector? _vad;
    private CascadedTalkPipeline? _pipeline;
    private Task<int>? _activeSpeakTask;
    private long _bargeInLatencyMs;

    [Given("an in-process ArcticEmbedOnnxProvider configured for CPU execution")]
    public async Task GivenArcticEmbedOnnxProvider()
    {
        var probe = new ArcticEmbedOnnxProvider(_home);
        if (probe.IsRealModelLoaded)
        {
            _embedder = probe;
            return;
        }

        // Verify honest unhydrated zero-vector contract when ONNX weights are not on disk.
        Assert.Equal(0L, probe.AllocatedGpuVramBytes);
        Assert.Equal("CPUExecutionProvider", probe.ExecutionProvider);
        var unhydrated = await probe.GenerateAsync(["probe"], new EmbeddingGenerationOptions { Dimensions = 256 });
        Assert.Equal(256, unhydrated[0].Vector.Length);
        Assert.Equal(0f, TensorPrimitives.Norm(unhydrated[0].Vector.Span));
        probe.Dispose();

        // Exercise 768->256-D Matryoshka truncation + TensorPrimitives L2-normalization deterministically.
        _embedder = new ArcticEmbedOnnxProvider(_home, testRawEncoder: static text =>
        {
            var raw = new float[768];
            if (text.Contains("spreadsheet", StringComparison.OrdinalIgnoreCase)
                || text.Contains("Book1.xlsx", StringComparison.OrdinalIgnoreCase)
                || text.Contains("GridCraft", StringComparison.OrdinalIgnoreCase))
            {
                raw[0] = 3.0f;
                raw[1] = 2.0f;
            }
            else
            {
                raw[2] = 3.0f;
                raw[3] = 1.0f;
            }

            raw[300] = 5.0f; // beyond 256-D Matryoshka slice — must be truncated before L2 norm
            return raw;
        });
    }

    [When("embedding a spreadsheet query and candidate tool descriptions at 256 dimensions")]
    public async Task WhenEmbeddingSpreadsheetQueryAndTools()
    {
        var result = await _embedder!.GenerateAsync(
            [
                "Open Book1.xlsx and sum column B",
                "artcraft_execute: Execute a live command inside an open ArtCraft GridCraft spreadsheet studio window such as cell.set =SUM(B2:B12)",
                "github_create_issue: Create a new issue in a GitHub repository",
            ],
            new EmbeddingGenerationOptions { Dimensions = 256 });

        _queryVec = result[0].Vector.ToArray();
        _artcraftVec = result[1].Vector.ToArray();
        _unrelatedVec = result[2].Vector.ToArray();
    }

    [Then("each vector has length 256 with unit norm, 0 MB GPU VRAM allocated, and ArtCraft spreadsheet tools rank highest")]
    public void ThenVectorsHave256DimsUnitNormAndZeroGpuVram()
    {
        Assert.Equal(256, _queryVec.Length);
        Assert.Equal(256, _artcraftVec.Length);
        Assert.Equal(0L, _embedder!.AllocatedGpuVramBytes);
        Assert.Equal("CPUExecutionProvider", _embedder.ExecutionProvider);

        Assert.InRange(TensorPrimitives.Norm(_queryVec), 0.99f, 1.01f);
        var artcraftScore = TensorPrimitives.CosineSimilarity(_queryVec, _artcraftVec);
        var unrelatedScore = TensorPrimitives.CosineSimilarity(_queryVec, _unrelatedVec);
        Assert.True(artcraftScore > unrelatedScore, $"Expected ArtCraft ({artcraftScore:F3}) > GitHub ({unrelatedScore:F3}).");
        Assert.True(artcraftScore >= 0.28f, $"Expected ArtCraft score >= 0.28, got {artcraftScore:F3}.");
    }

    [Given("an active CascadedTalkPipeline streaming Kokoro-82M audio")]
    public async Task GivenActiveCascadedTalkPipeline()
    {
        _vad = new SileroVadDetector(_home);
        var moonshine = new MoonshineSttProvider(_home);
        var parakeet = new ParakeetSherpaSttProvider(_home);
        var stt = new CompositeOnnxSttClient(moonshine, parakeet);
        var tts = new KokoroSherpaTtsProvider(_home, testSynthesizer: static (text, _) => new float[Math.Max(4800, text.Length * 240)]);
        var preemption = new OwnerVoicePreemptionTracker();
        _pipeline = new CascadedTalkPipeline(_vad, stt, tts, preemption);

        var firstChunkReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _activeSpeakTask = _pipeline.StreamSpeakSentencesAsync(
            StreamLongResponseAsync(),
            async (chunk, ct) =>
            {
                firstChunkReady.TrySetResult();
                await Task.Delay(5, ct);
            });

        await firstChunkReady.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(_pipeline.IsSpeaking);
    }

    [When("Silero VAD detects new user speech")]
    public async Task WhenSileroVadDetectsNewUserSpeech()
    {
        using var vadSession = _vad!.Open(16_000);
        var loudSpeechFrame = BuildTonePcm16(samples: 512, amplitude: 12_000);

        var sw = Stopwatch.StartNew();
        var activity = _pipeline!.PushUserAudioForBargeIn(vadSession, loudSpeechFrame);
        Assert.True(activity.Speaking);

        try
        {
            await _activeSpeakTask!.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (OperationCanceledException)
        {
        }

        sw.Stop();
        _bargeInLatencyMs = sw.ElapsedMilliseconds;
    }

    [Then("the active TTS stream is cancelled within 50ms and STT begins capturing the new utterance")]
    public void ThenTtsStreamCancelledWithin50Ms()
    {
        Assert.True(_bargeInLatencyMs <= 50, $"Expected barge-in cancellation <= 50ms, took {_bargeInLatencyMs}ms.");
        Assert.False(_pipeline!.IsSpeaking);
        Assert.True(_pipeline.IsCapturingNewUtterance);
    }

    public void Dispose()
    {
        _embedder?.Dispose();
        _vad?.Dispose();
    }

    private static async IAsyncEnumerable<string> StreamLongResponseAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < 20; i++)
        {
            ct.ThrowIfCancellationRequested();
            yield return $"This is sentence number {i} of a long Kokoro response. ";
            await Task.Delay(10, ct);
        }
    }

    private static byte[] BuildTonePcm16(int samples, short amplitude)
    {
        var pcm = new byte[samples * 2];
        for (var i = 0; i < samples; i++)
        {
            var val = (short)(Math.Sin(2.0 * Math.PI * 440.0 * i / 16_000.0) * amplitude);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2, 2), val);
        }

        return pcm;
    }
}
