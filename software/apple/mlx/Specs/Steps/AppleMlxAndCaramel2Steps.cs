using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Apple.Software.Mlx.Internal;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;
using Reqnroll;
using Xunit;

namespace Apple.Software.Mlx.Specs;

[Binding]
public sealed class AppleMlxAndCaramel2Steps
{
    private const long GiB = 1024L * 1024L * 1024L;
    private const string NeutralHealthySummary = "transport-probe-ready";
    private const string NeutralUnavailableSummary = "transport-probe-offline";

    private FakeMlxTransport? _transport;
    private FakeTimeProvider? _clock;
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
        _transport = new FakeMlxTransport(available: true);
        _clock = new FakeTimeProvider();
        _factory = new AppleMlxClientFactory(_transport, hardwareOverride: _hardware, clock: _clock);
        _tts = new Caramel2MlxTtsSynthesizer(_transport);
    }

    [Given("an AppleMlxClientFactory on a Windows x64 host")]
    public void GivenWindowsHost()
    {
        _hardware = new HardwareCapabilityProfile(32L * GiB, 16L * GiB, 512L * GiB, [Accelerator.Cuda, Accelerator.Cpu], RecommendedTier: 3);
        _transport = new FakeMlxTransport(available: true);
        _clock = new FakeTimeProvider();
        _factory = new AppleMlxClientFactory(_transport, hardwareOverride: _hardware, clock: _clock);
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

    [Then("probing Apple MLX delegates to the transport and reports healthy status")]
    public void ThenHealthy()
    {
        Assert.Equal(1, _transport!.ProbeCalls);
        Assert.True(_health.IsHealthy);
        Assert.Equal(NeutralHealthySummary, _health.Summary);
    }

    [Then("Apple MLX enforces Supports capability and model checks")]
    public void ThenSupportsChecksPass()
    {
        Assert.True(_factory!.Supports(new ModelId("mlx/qwen-2.5-7b"), ModelAbilities.Text));
        Assert.True(_factory.Supports(new ModelId("apple-mlx/llama-3.2-3b"), ModelAbilities.Text));
        Assert.True(_factory.Supports(new ModelId("caramel-2"), ModelAbilities.Speak));
        Assert.False(_factory.Supports(new ModelId("mlx/qwen-2.5-7b"), ModelAbilities.Embed));
        Assert.False(_factory.Supports(new ModelId("mlx/qwen-2.5-7b"), ModelAbilities.Hear));
        Assert.False(_factory.Supports(new ModelId("openai/gpt-4o"), ModelAbilities.Text));
    }

    [Then("Apple MLX chat clients strip {string} and {string} prefixes, propagate metadata, and retry a single TimeoutException")]
    public async Task ThenChatClientsNormalizeAndRetry(string firstPrefix, string secondPrefix)
    {
        // 1. Verify first prefix ("mlx/") stripping, metadata propagation, and single TimeoutException retry.
        const string firstModel = "qwen-2.5-7b";
        using (var client = _factory!.CreateChatClient(new ModelId($"{firstPrefix}{firstModel}")))
        {
            var metadata = client.GetService<ChatClientMetadata>();
            Assert.NotNull(metadata);
            Assert.Equal("Apple.Mlx", metadata!.ProviderName);
            Assert.Equal(firstModel, metadata.DefaultModelId);

            var firstAttemptStarted = new TestSignalBarrier();
            _transport!.ResetCompletions();
            _transport.ConfigureTimeoutFailures(1, firstAttemptStarted);

            var responseTask = client.GetResponseAsync([new ChatMessage(ChatRole.User, "Hello MLX.")]);
            await firstAttemptStarted.WaitAsync();
            Assert.False(responseTask.IsCompleted);

            _clock!.Advance(TimeSpan.FromMilliseconds(150));
            var response = await responseTask.WaitAsync(TestSignalBarrier.DefaultDeadlockTimeout);

            Assert.Equal(2, _transport.CompleteCalls);
            Assert.Equal([firstModel, firstModel], _transport.ReceivedModelIds);
            Assert.Equal(firstModel, response.ModelId);
            Assert.Equal("neutral-completion", response.Text);
        }

        // 2. Verify second prefix ("apple-mlx/") stripping, metadata propagation, and retry exhaustion after 2 timeouts.
        const string secondModel = "llama-3.2-3b";
        using (var client = _factory.CreateChatClient(new ModelId($"{secondPrefix}{secondModel}")))
        {
            var metadata = client.GetService<ChatClientMetadata>();
            Assert.NotNull(metadata);
            Assert.Equal("Apple.Mlx", metadata!.ProviderName);
            Assert.Equal(secondModel, metadata.DefaultModelId);

            _transport!.ResetCompletions();
            var okResponse = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Check prefix.")]);
            Assert.Equal(secondModel, okResponse.ModelId);
            Assert.Equal([secondModel], _transport.ReceivedModelIds);

            var exhaustedFirstAttempt = new TestSignalBarrier();
            _transport.ResetCompletions();
            _transport.ConfigureTimeoutFailures(2, exhaustedFirstAttempt);

            var failingTask = client.GetResponseAsync([new ChatMessage(ChatRole.User, "Retry exhaustion.")]);
            await exhaustedFirstAttempt.WaitAsync();
            _clock!.Advance(TimeSpan.FromMilliseconds(150));

            await Assert.ThrowsAsync<TimeoutException>(() => failingTask.WaitAsync(TestSignalBarrier.DefaultDeadlockTimeout));
            Assert.Equal(2, _transport.CompleteCalls);
        }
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

    [Then("probing Apple MLX skips the transport probe and reports unavailable")]
    public void ThenUnavailable()
    {
        Assert.Equal(0, _transport!.ProbeCalls);
        Assert.False(_health.IsHealthy);
    }

    private sealed class FakeMlxTransport(bool available) : IMlxSidecarTransport
    {
        private int _timeoutsRemaining;
        private TestSignalBarrier? _firstTimeoutBarrier;

        public int ProbeCalls { get; private set; }
        public int CompleteCalls { get; private set; }
        public List<string> ReceivedModelIds { get; } = [];

        public void ConfigureTimeoutFailures(int count, TestSignalBarrier firstTimeoutBarrier)
        {
            _timeoutsRemaining = count;
            _firstTimeoutBarrier = firstTimeoutBarrier;
        }

        public void ResetCompletions()
        {
            CompleteCalls = 0;
            ReceivedModelIds.Clear();
        }

        public ValueTask<(bool Available, string Summary)> ProbeAsync(CancellationToken ct = default)
        {
            ProbeCalls++;
            return ValueTask.FromResult(available
                ? (true, NeutralHealthySummary)
                : (false, NeutralUnavailableSummary));
        }

        public Task<string> CompleteChatAsync(string modelId, IReadOnlyList<ChatMessage> messages, ChatOptions? options, CancellationToken ct = default)
        {
            CompleteCalls++;
            ReceivedModelIds.Add(modelId);
            if (_timeoutsRemaining > 0)
            {
                _timeoutsRemaining--;
                _firstTimeoutBarrier?.Signal();
                return Task.FromException<string>(new TimeoutException("simulated transient timeout"));
            }

            return Task.FromResult("neutral-completion");
        }

        public async IAsyncEnumerable<string> StreamChatAsync(
            string modelId,
            IReadOnlyList<ChatMessage> messages,
            ChatOptions? options,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            ReceivedModelIds.Add(modelId);
            yield return "neutral-chunk";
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
