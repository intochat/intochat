using System.Runtime.CompilerServices;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using Microsoft.Extensions.AI;
using Microsoft.Software.FoundryLocal.Internal;
using Reqnroll;
using Xunit;

namespace Microsoft.Software.FoundryLocal.Specs;

[Binding]
public sealed class FoundryLocalNpuSteps
{
    private FoundryLocalClientFactory? _factory;
    private int _effectivePriority;
    private RuntimeHealth _health;

    [Given("a FoundryLocalClientFactory with an available Copilot+ NPU backend")]
    public void GivenAvailableNpuBackend()
    {
        var hw = new HardwareCapabilityProfile(16L * 1024 * 1024 * 1024, 0, 128L * 1024 * 1024 * 1024, [Accelerator.Npu, Accelerator.Cpu], RecommendedTier: 1, IsOnBattery: true);
        _factory = new FoundryLocalClientFactory(new FakeFoundryBackend(hasNpu: true), hardwareOverride: hw);
    }

    [Given("a FoundryLocalClientFactory on a desktop without an NPU")]
    public void GivenDesktopWithoutNpu()
    {
        var hw = new HardwareCapabilityProfile(32L * 1024 * 1024 * 1024, 16L * 1024 * 1024 * 1024, 256L * 1024 * 1024 * 1024, [Accelerator.Cuda, Accelerator.Cpu], RecommendedTier: 3, IsOnBattery: false);
        _factory = new FoundryLocalClientFactory(new FakeFoundryBackend(hasNpu: false), hardwareOverride: hw);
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

    [Then("probing Foundry Local reports healthy NPU status")]
    public void ThenProbingHealthy()
    {
        Assert.True(_health.IsHealthy);
        Assert.Contains("NPU", _health.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Then("probing Foundry Local reports unavailable with llama.cpp fallback guidance")]
    public void ThenProbingUnavailable()
    {
        Assert.False(_health.IsHealthy);
        Assert.Contains("llama.cpp", _health.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Then("calling the MEAI IChatClient for {string} returns a valid assistant response")]
    public async Task ThenMeaiChatClientReturnsResponse(string modelId)
    {
        Assert.True(_factory!.Supports(new ModelId(modelId), ModelAbilities.Text));
        using var client = _factory.CreateChatClient(new ModelId(modelId));
        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Summarize status.")]);
        Assert.Contains("phi-4-mini", response.Text, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FakeFoundryBackend(bool hasNpu) : IFoundryLocalBackend
    {
        public ValueTask<(bool HasNpu, string Summary)> ProbeNpuAsync(CancellationToken ct = default)
            => ValueTask.FromResult(hasNpu
                ? (true, "Foundry Local NPU ready (QNNExecutionProvider · phi-4-mini · 0 W dGPU)")
                : (false, "No NPU detected; falling back to llama.cpp."));

        public Task<string> CompleteAsync(string modelAlias, IReadOnlyList<ChatMessage> messages, ChatOptions? options, CancellationToken ct = default)
            => Task.FromResult($"[npu:{modelAlias}] OK ({messages.Count} messages)");

        public async IAsyncEnumerable<string> StreamCompleteAsync(
            string modelAlias,
            IReadOnlyList<ChatMessage> messages,
            ChatOptions? options,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            yield return $"[npu:{modelAlias}] ";
            await Task.Yield();
            yield return "OK";
        }
    }
}
