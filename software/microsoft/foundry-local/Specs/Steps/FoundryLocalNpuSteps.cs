using System.Runtime.CompilerServices;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Software.FoundryLocal.Internal;
using Reqnroll;
using Xunit;

namespace Microsoft.Software.FoundryLocal.Specs;

[Binding]
public sealed class FoundryLocalNpuSteps
{
    private const string NeutralHealthySummary = "backend-probe-ready";
    private const string NeutralUnavailableSummary = "backend-probe-offline";

    private FakeFoundryBackend? _backend;
    private FakeTimeProvider? _clock;
    private FoundryLocalClientFactory? _factory;
    private int _effectivePriority;
    private RuntimeHealth _health;

    [Given("a FoundryLocalClientFactory with an available Copilot+ NPU backend")]
    public void GivenAvailableNpuBackend()
    {
        var hw = new HardwareCapabilityProfile(16L * 1024 * 1024 * 1024, 0, 128L * 1024 * 1024 * 1024, [Accelerator.Npu, Accelerator.Cpu], RecommendedTier: 1, IsOnBattery: true);
        _backend = new FakeFoundryBackend(hasNpu: true);
        _clock = new FakeTimeProvider();
        _factory = new FoundryLocalClientFactory(_backend, hardwareOverride: hw, clock: _clock);
    }

    [Given("a FoundryLocalClientFactory on a desktop without an NPU")]
    public void GivenDesktopWithoutNpu()
    {
        var hw = new HardwareCapabilityProfile(32L * 1024 * 1024 * 1024, 16L * 1024 * 1024 * 1024, 256L * 1024 * 1024 * 1024, [Accelerator.Cuda, Accelerator.Cpu], RecommendedTier: 3, IsOnBattery: false);
        _backend = new FakeFoundryBackend(hasNpu: true);
        _clock = new FakeTimeProvider();
        _factory = new FoundryLocalClientFactory(_backend, hardwareOverride: hw, clock: _clock);
    }

    [When("I evaluate priority on a Windows Copilot+ laptop running on battery")]
    public async Task WhenEvaluateBatteryNpu()
    {
        var hw = new HardwareCapabilityProfile(16L * 1024 * 1024 * 1024, 0, 128L * 1024 * 1024 * 1024, [Accelerator.Npu, Accelerator.Cpu], RecommendedTier: 1, IsOnBattery: true);
        _effectivePriority = _factory!.GetEffectivePriority(hw);
        _health = await _factory.ProbeAsync();
    }

    [When("I evaluate priority on a desktop without an NPU")]
    public async Task WhenEvaluateDesktopNoNpu()
    {
        var hw = new HardwareCapabilityProfile(32L * 1024 * 1024 * 1024, 16L * 1024 * 1024 * 1024, 256L * 1024 * 1024 * 1024, [Accelerator.Cuda, Accelerator.Cpu], RecommendedTier: 3, IsOnBattery: false);
        _effectivePriority = _factory!.GetEffectivePriority(hw);
        _health = await _factory.ProbeAsync();
    }

    [Then("the Foundry Local effective priority is {int}")]
    public void ThenEffectivePriorityIs(int expected) => Assert.Equal(expected, _effectivePriority);

    [Then("probing Foundry Local delegates to the backend and reports healthy status")]
    public void ThenProbingHealthy()
    {
        Assert.Equal(1, _backend!.ProbeCalls);
        Assert.True(_health.IsHealthy);
        Assert.Equal(NeutralHealthySummary, _health.Summary);
    }

    [Then("probing Foundry Local skips the backend probe and reports unavailable with llama.cpp fallback guidance")]
    public void ThenProbingUnavailable()
    {
        Assert.Equal(0, _backend!.ProbeCalls);
        Assert.False(_health.IsHealthy);
        Assert.Contains("llama.cpp", _health.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Then("Foundry Local enforces Supports capability and model checks")]
    public void ThenSupportsChecksPass()
    {
        Assert.True(_factory!.Supports(new ModelId("foundry-local/phi-4-mini"), ModelAbilities.Text));
        Assert.True(_factory.Supports(new ModelId("phi-4-mini"), ModelAbilities.Text));
        Assert.False(_factory.Supports(new ModelId("foundry-local/phi-4-mini"), ModelAbilities.Embed));
        Assert.False(_factory.Supports(new ModelId("foundry-local/phi-4-mini"), ModelAbilities.Hear));
        Assert.False(_factory.Supports(new ModelId("foundry-local/phi-4-mini"), ModelAbilities.Speak));
        Assert.False(_factory.Supports(new ModelId("openai/gpt-4o"), ModelAbilities.Text));
    }

    [Then("calling the MEAI IChatClient for {string} strips the prefix, propagates metadata, and retries a single TimeoutException")]
    public async Task ThenMeaiChatClientNormalizesAndRetries(string modelId)
    {
        const string expectedAlias = "phi-4-mini";

        using var client = _factory!.CreateChatClient(new ModelId(modelId));
        var metadata = client.GetService<ChatClientMetadata>();
        Assert.NotNull(metadata);
        Assert.Equal("Microsoft.FoundryLocal", metadata!.ProviderName);
        Assert.Equal(expectedAlias, metadata.DefaultModelId);

        // 1. Single transient TimeoutException is retried once after 150ms via FakeTimeProvider.
        var firstAttemptStarted = new TestSignalBarrier();
        _backend!.ConfigureTimeoutFailures(1, firstAttemptStarted);

        var responseTask = client.GetResponseAsync([new ChatMessage(ChatRole.User, "Summarize status.")]);
        await firstAttemptStarted.WaitAsync();
        Assert.False(responseTask.IsCompleted);

        _clock!.Advance(TimeSpan.FromMilliseconds(150));
        var response = await responseTask.WaitAsync(TestSignalBarrier.DefaultDeadlockTimeout);

        Assert.Equal(2, _backend.CompleteCalls);
        Assert.Equal([expectedAlias, expectedAlias], _backend.ReceivedModelAliases);
        Assert.Equal(expectedAlias, response.ModelId);
        Assert.Equal("neutral-completion", response.Text);

        // 2. Two consecutive TimeoutExceptions exhaust MaxRetryAttempts = 1 and propagate TimeoutException.
        var exhaustedFirstAttempt = new TestSignalBarrier();
        _backend.ResetCompletions();
        _backend.ConfigureTimeoutFailures(2, exhaustedFirstAttempt);

        var failingTask = client.GetResponseAsync([new ChatMessage(ChatRole.User, "Retry exhaustion.")]);
        await exhaustedFirstAttempt.WaitAsync();
        _clock.Advance(TimeSpan.FromMilliseconds(150));

        await Assert.ThrowsAsync<TimeoutException>(() => failingTask.WaitAsync(TestSignalBarrier.DefaultDeadlockTimeout));
        Assert.Equal(2, _backend.CompleteCalls);
    }

    private sealed class FakeFoundryBackend(bool hasNpu) : IFoundryLocalBackend
    {
        private int _timeoutsRemaining;
        private TestSignalBarrier? _firstTimeoutBarrier;

        public int ProbeCalls { get; private set; }
        public int CompleteCalls { get; private set; }
        public List<string> ReceivedModelAliases { get; } = [];

        public void ConfigureTimeoutFailures(int count, TestSignalBarrier firstTimeoutBarrier)
        {
            _timeoutsRemaining = count;
            _firstTimeoutBarrier = firstTimeoutBarrier;
        }

        public void ResetCompletions()
        {
            CompleteCalls = 0;
            ReceivedModelAliases.Clear();
        }

        public ValueTask<(bool HasNpu, string Summary)> ProbeNpuAsync(CancellationToken ct = default)
        {
            ProbeCalls++;
            return ValueTask.FromResult(hasNpu
                ? (true, NeutralHealthySummary)
                : (false, NeutralUnavailableSummary));
        }

        public Task<string> CompleteAsync(string modelAlias, IReadOnlyList<ChatMessage> messages, ChatOptions? options, CancellationToken ct = default)
        {
            CompleteCalls++;
            ReceivedModelAliases.Add(modelAlias);
            if (_timeoutsRemaining > 0)
            {
                _timeoutsRemaining--;
                _firstTimeoutBarrier?.Signal();
                return Task.FromException<string>(new TimeoutException("simulated transient timeout"));
            }

            return Task.FromResult("neutral-completion");
        }

        public async IAsyncEnumerable<string> StreamCompleteAsync(
            string modelAlias,
            IReadOnlyList<ChatMessage> messages,
            ChatOptions? options,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            ReceivedModelAliases.Add(modelAlias);
            yield return "neutral-chunk";
            await Task.Yield();
        }
    }
}
