using System.Buffers.Binary;
using System.Numerics.Tensors;
using System.Runtime.CompilerServices;
using IntoChat.Software.Perception.Internal;
using IntoChat.Testing;
using Microsoft.Extensions.AI;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Perception.Specs.Steps;

[Binding]
public sealed class OnnxPerceptionSteps : IDisposable
{
    private ArcticEmbedOnnxProvider? _unhydratedOrRealEmbedder;
    private ArcticEmbedOnnxProvider? _mathEmbedder;
    private float[] _unhydratedVec = [];
    private float[] _matryoshka256Vec = [];
    private float[] _clampedMinVec = [];
    private float[] _clampedMaxVec = [];
    private float[]? _realQueryVec;
    private float[]? _realArtcraftVec;
    private float[]? _realUnrelatedVec;

    private SileroVadDetector? _vad;
    private CascadedTalkPipeline? _pipeline;
    private Task<int>? _activeSpeakTask;
    private CancellationToken _activeChunkToken;
    private bool _tokenCancelledImmediately;
    private bool _speakTaskCancelled;
    private int _chunksEmittedBeforeBargeIn;
    private int _totalChunksObserved;

    [Given("an in-process ArcticEmbedOnnxProvider configured for CPU execution")]
    public void GivenArcticEmbedOnnxProvider()
    {
        _unhydratedOrRealEmbedder = new ArcticEmbedOnnxProvider();

        // Pure mathematical 768-D raw encoder (no keyword branching):
        // Indices 0..1 form a 3-4-5 right triangle (expected 256-D unit vector: [0.6, 0.8, 0, ...]).
        // Indices >= 256 contain large sentinel magnitudes that MUST be truncated before L2 normalization.
        _mathEmbedder = new ArcticEmbedOnnxProvider(testRawEncoder: static _ =>
        {
            var raw = new float[768];
            raw[0] = 3.0f;
            raw[1] = 4.0f;
            raw[256] = 100.0f;
            raw[300] = 500.0f;
            raw[767] = -999.0f;
            return raw;
        });
    }

    [When("embedding test inputs across Matryoshka and clamped dimensions")]
    public async Task WhenEmbeddingAcrossMatryoshkaAndClampedDimensions()
    {
        Assert.NotNull(_unhydratedOrRealEmbedder);
        Assert.NotNull(_mathEmbedder);

        var probeResult = await _unhydratedOrRealEmbedder!.GenerateAsync(
            ["unhydrated-probe"],
            new EmbeddingGenerationOptions { Dimensions = 256 });
        _unhydratedVec = probeResult[0].Vector.ToArray();

        var matryoshkaResult = await _mathEmbedder!.GenerateAsync(
            ["deterministic-math-input"],
            new EmbeddingGenerationOptions { Dimensions = 256 });
        _matryoshka256Vec = matryoshkaResult[0].Vector.ToArray();

        var minClampResult = await _mathEmbedder.GenerateAsync(
            ["clamp-min-input"],
            new EmbeddingGenerationOptions { Dimensions = 8 });
        _clampedMinVec = minClampResult[0].Vector.ToArray();

        var maxClampResult = await _mathEmbedder.GenerateAsync(
            ["clamp-max-input"],
            new EmbeddingGenerationOptions { Dimensions = 2048 });
        _clampedMaxVec = maxClampResult[0].Vector.ToArray();

        if (_unhydratedOrRealEmbedder.IsRealModelLoaded)
        {
            var semanticResult = await _unhydratedOrRealEmbedder.GenerateAsync(
                [
                    "Open Book1.xlsx and sum column B",
                    "artcraft_execute: Execute a live command inside an open ArtCraft GridCraft spreadsheet studio window such as cell.set =SUM(B2:B12)",
                    "github_create_issue: Create a new issue in a GitHub repository",
                ],
                new EmbeddingGenerationOptions { Dimensions = 256 });

            _realQueryVec = semanticResult[0].Vector.ToArray();
            _realArtcraftVec = semanticResult[1].Vector.ToArray();
            _realUnrelatedVec = semanticResult[2].Vector.ToArray();
        }
    }

    [Then("unhydrated embeddings return zero vectors, Matryoshka truncation excludes dimensions above 256 before L2 normalization, dimensions clamp to 32 through 768, and 0 MB GPU VRAM is allocated")]
    public void ThenVectorsVerifyMatryoshkaL2NormClampingAndZeroVram()
    {
        Assert.NotNull(_unhydratedOrRealEmbedder);
        Assert.NotNull(_mathEmbedder);

        Assert.Equal(0L, _unhydratedOrRealEmbedder!.AllocatedGpuVramBytes);
        Assert.Equal("CPUExecutionProvider", _unhydratedOrRealEmbedder.ExecutionProvider);
        Assert.Equal(0L, _mathEmbedder!.AllocatedGpuVramBytes);
        Assert.Equal("CPUExecutionProvider", _mathEmbedder.ExecutionProvider);

        // 1. Unhydrated zero-vector contract when ONNX weights are absent on disk.
        Assert.Equal(256, _unhydratedVec.Length);
        if (!_unhydratedOrRealEmbedder.IsRealModelLoaded)
        {
            Assert.Equal(0f, TensorPrimitives.Norm(_unhydratedVec));
        }

        // 2. Exact 768->256 Matryoshka truncation + exclusion of dims >= 256 + L2 unit normalization.
        Assert.Equal(256, _matryoshka256Vec.Length);
        Assert.InRange(TensorPrimitives.Norm(_matryoshka256Vec), 0.9999f, 1.0001f);
        Assert.InRange(_matryoshka256Vec[0], 0.5999f, 0.6001f);
        Assert.InRange(_matryoshka256Vec[1], 0.7999f, 0.8001f);
        for (var i = 2; i < _matryoshka256Vec.Length; i++)
        {
            Assert.Equal(0f, _matryoshka256Vec[i]);
        }

        // 3. Dimension clamping: < 32 clamps to 32, > 768 clamps to 768.
        Assert.Equal(32, _clampedMinVec.Length);
        Assert.InRange(TensorPrimitives.Norm(_clampedMinVec), 0.9999f, 1.0001f);
        Assert.InRange(_clampedMinVec[0], 0.5999f, 0.6001f);
        Assert.InRange(_clampedMinVec[1], 0.7999f, 0.8001f);

        Assert.Equal(768, _clampedMaxVec.Length);
        Assert.InRange(TensorPrimitives.Norm(_clampedMaxVec), 0.9999f, 1.0001f);
        // At 768 dimensions the large tail values at 256/300/767 ARE included, shrinking dim 0 far below 0.6.
        Assert.True(_clampedMaxVec[0] < 0.01f, $"Expected 768-D vector to include tail dimensions, got dim[0]={_clampedMaxVec[0]}.");

        // 4. Semantic cosine-similarity ranking is strictly gated on a real loaded ONNX model.
        if (_unhydratedOrRealEmbedder.IsRealModelLoaded)
        {
            Assert.NotNull(_realQueryVec);
            Assert.NotNull(_realArtcraftVec);
            Assert.NotNull(_realUnrelatedVec);
            Assert.InRange(TensorPrimitives.Norm(_realQueryVec!), 0.99f, 1.01f);
            var artcraftScore = TensorPrimitives.CosineSimilarity(_realQueryVec!, _realArtcraftVec!);
            var unrelatedScore = TensorPrimitives.CosineSimilarity(_realQueryVec!, _realUnrelatedVec!);
            Assert.True(artcraftScore > unrelatedScore, $"Expected ArtCraft ({artcraftScore:F3}) > GitHub ({unrelatedScore:F3}).");
            Assert.True(artcraftScore >= 0.28f, $"Expected ArtCraft score >= 0.28, got {artcraftScore:F3}.");
        }
    }

    [Given("an active CascadedTalkPipeline streaming Kokoro-82M audio")]
    public async Task GivenActiveCascadedTalkPipeline()
    {
        _vad = new SileroVadDetector();
        var moonshine = new MoonshineSttProvider();
        var parakeet = new ParakeetSherpaSttProvider();
        var stt = new CompositeOnnxSttClient(moonshine, parakeet);
        var tts = new KokoroSherpaTtsProvider(testSynthesizer: static (text, _) => new float[Math.Max(4800, text.Length * 240)]);
        var preemption = new OwnerVoicePreemptionTracker();
        _pipeline = new CascadedTalkPipeline(_vad, stt, tts, preemption);

        _totalChunksObserved = 0;
        _chunksEmittedBeforeBargeIn = 0;
        _tokenCancelledImmediately = false;
        _speakTaskCancelled = false;

        var firstChunkEntered = new TestSignalBarrier<CancellationToken>();
        _activeSpeakTask = _pipeline.StreamSpeakSentencesAsync(
            StreamLongResponseAsync(),
            async (_, ct) =>
            {
                Interlocked.Increment(ref _totalChunksObserved);
                firstChunkEntered.Signal(ct);
                await AsyncCancellationTestHelper.WaitForCancellationAsync(ct);
            });

        _activeChunkToken = await firstChunkEntered.WaitAsync();
        Assert.False(_activeChunkToken.IsCancellationRequested);
        Assert.True(_pipeline.IsSpeaking);
    }

    [When("Silero VAD detects new user speech")]
    public async Task WhenSileroVadDetectsNewUserSpeech()
    {
        using var vadSession = _vad!.Open(16_000);
        var loudSpeechFrame = BuildTonePcm16(samples: 512, amplitude: 12_000);

        _chunksEmittedBeforeBargeIn = Volatile.Read(ref _totalChunksObserved);
        var activity = _pipeline!.PushUserAudioForBargeIn(vadSession, loudSpeechFrame);
        Assert.True(activity.Speaking);

        // PushUserAudioForBargeIn must cancel the active TTS token synchronously before returning.
        _tokenCancelledImmediately = _activeChunkToken.IsCancellationRequested;
        _speakTaskCancelled = await AsyncCancellationTestHelper.ExpectCancelledAsync(_activeSpeakTask!);
    }

    [Then("the active TTS stream is cancelled immediately without emitting extra audio chunks and STT begins capturing the new utterance")]
    public void ThenTtsStreamCancelledImmediately()
    {
        Assert.True(_tokenCancelledImmediately, "Expected active TTS CancellationToken to be cancelled synchronously on barge-in.");
        Assert.True(_speakTaskCancelled, "Expected active TTS streaming task to terminate via OperationCanceledException.");
        Assert.False(_pipeline!.IsSpeaking);
        Assert.True(_pipeline.IsCapturingNewUtterance);
        Assert.Equal(_chunksEmittedBeforeBargeIn, Volatile.Read(ref _totalChunksObserved));
    }

    public void Dispose()
    {
        _unhydratedOrRealEmbedder?.Dispose();
        _mathEmbedder?.Dispose();
        _vad?.Dispose();
    }

    private static async IAsyncEnumerable<string> StreamLongResponseAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < 20; i++)
        {
            ct.ThrowIfCancellationRequested();
            yield return $"This is sentence number {i} of a long Kokoro response. ";
            await Task.Yield();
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
