using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Apple.Software.Mlx.Internal;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using Microsoft.Extensions.AI;
using Reqnroll;
using Xunit;

namespace Apple.Software.Mlx.Specs;

[Binding]
public sealed class AppleMlxAndCaramel2Steps
{
    private const long GiB = 1024L * 1024L * 1024L;
    private AppleMlxClientFactory? _factory;
    private Caramel2MlxTtsSynthesizer? _tts;
    private HardwareCapabilityProfile? _hardware;
    private int _priority;
    private RuntimeHealth _health;
    private readonly List<byte[]> _wavChunks = [];

    [Given("an AppleMlxClientFactory and Caramel2MlxTtsSynthesizer on an Apple Silicon Mac with 24 GB unified memory")]
    public void GivenAppleSilicon24Gb()
    {
        _hardware = new HardwareCapabilityProfile(24L * GiB, 0, 512L * GiB, [Accelerator.Metal, Accelerator.Cpu], RecommendedTier: 2);
        var transport = new FakeMlxTransport(available: true);
        _factory = new AppleMlxClientFactory(transport, hardwareOverride: _hardware);
        _tts = new Caramel2MlxTtsSynthesizer(transport);
    }

    [Given("an AppleMlxClientFactory on a Windows x64 host")]
    public void GivenWindowsHost()
    {
        _hardware = new HardwareCapabilityProfile(32L * GiB, 16L * GiB, 512L * GiB, [Accelerator.Cuda, Accelerator.Cpu], RecommendedTier: 3);
        _factory = new AppleMlxClientFactory(new FakeMlxTransport(available: false), hardwareOverride: _hardware);
    }

    [When("I probe Apple MLX and synthesize {string} with Caramel-2")]
    public async Task WhenProbeAndSynthesize(string text)
    {
        _priority = _factory!.GetEffectivePriority(_hardware!);
        _health = await _factory.ProbeAsync();
        _wavChunks.Clear();
        await foreach (var update in _tts!.GetStreamingAudioAsync(text))
        {
            foreach (var data in update.Contents.OfType<DataContent>())
            {
                _wavChunks.Add(data.Data.ToArray());
            }
        }
    }

    [When("I probe Apple MLX on the non-Apple host")]
    public async Task WhenProbeNonApple()
    {
        _priority = _factory!.GetEffectivePriority(_hardware!);
        _health = await _factory.ProbeAsync();
    }

    [Then("the Apple MLX effective priority is {int}")]
    public void ThenPriorityIs(int expected) => Assert.Equal(expected, _priority);

    [Then("probing Apple MLX reports healthy zero-Python mlx-c status")]
    public void ThenHealthy()
    {
        Assert.True(_health.IsHealthy);
        Assert.Contains("mlx-c", _health.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Then("the Caramel-2 streaming response emits valid {int} Hz WAV audio chunks")]
    public void ThenValidWavChunks(int expectedSampleRate)
    {
        Assert.NotEmpty(_wavChunks);
        foreach (var wav in _wavChunks)
        {
            Assert.True(wav.Length > 44);
            Assert.Equal((byte)'R', wav[0]);
            Assert.Equal((byte)'I', wav[1]);
            Assert.Equal((byte)'F', wav[2]);
            Assert.Equal((byte)'F', wav[3]);
            var sampleRate = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24, 4));
            Assert.Equal(expectedSampleRate, sampleRate);
        }
    }

    [Then("probing Apple MLX reports unavailable")]
    public void ThenUnavailable() => Assert.False(_health.IsHealthy);

    private sealed class FakeMlxTransport(bool available) : IMlxSidecarTransport
    {
        public ValueTask<(bool Available, string Summary)> ProbeAsync(CancellationToken ct = default)
            => ValueTask.FromResult(available
                ? (true, "Apple MLX ready (intochat-mlx-voice · zero-Python mlx-c)")
                : (false, "Apple MLX unavailable on non-Apple host."));

        public Task<string> CompleteChatAsync(string modelId, IReadOnlyList<ChatMessage> messages, ChatOptions? options, CancellationToken ct = default)
            => Task.FromResult($"[mlx:{modelId}] OK");

        public async IAsyncEnumerable<string> StreamChatAsync(
            string modelId,
            IReadOnlyList<ChatMessage> messages,
            ChatOptions? options,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            yield return $"[mlx:{modelId}] OK";
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<byte[]> StreamCaramel2Pcm48KhzAsync(
            string text,
            string? voiceId,
            float speed,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            // Two 40 ms 48 kHz mono 16-bit PCM chunks (3840 bytes each)
            yield return new byte[3_840];
            await Task.Yield();
            yield return new byte[3_840];
        }
    }
}
