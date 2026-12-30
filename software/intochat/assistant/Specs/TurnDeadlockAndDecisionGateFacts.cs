using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Memory;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Software.Assistant.Internal;
using IntoChat.Software.Assistant.Internal.Tools;
using Microsoft.Extensions.Options;
using Orleans.Concurrency;
using Xunit;

namespace IntoChat.Software.Assistant.Specs;

public sealed class TurnDeadlockAndDecisionGateFacts
{
    [Fact]
    public void IAgentTurnSinkCallbacksAreMarkedAlwaysInterleave()
    {
        var methods = new[]
        {
            nameof(IAgentTurnSink.BeginReplyAsync),
            nameof(IAgentTurnSink.StreamEventAsync),
            nameof(IAgentTurnSink.StreamDeltaAsync),
            nameof(IAgentTurnSink.CompleteReplyAsync),
            nameof(IAgentTurnSink.FailReplyAsync),
        };

        foreach (var name in methods)
        {
            var overloads = typeof(IAgentTurnSink)
                .GetMethods()
                .Where(m => string.Equals(m.Name, name, StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(overloads);
            foreach (var method in overloads)
            {
                Assert.True(
                    method.IsDefined(typeof(AlwaysInterleaveAttribute), inherit: false),
                    $"IAgentTurnSink.{name} must be [AlwaysInterleave] to prevent Conversation <-> Assistant grain deadlock.");
            }
        }
    }

    [Fact]
    public async Task DecisionGateCalibratedReceiptDoesNotShortCircuitLlmTurn()
    {
        var ct = TestContext.Current.CancellationToken;
        var pipeline = new TurnPipeline(
            new FakeProviderChatClientFactory(),
            new Internal.Capabilities.CompositeEmbeddingGenerator(),
            Microsoft.Extensions.Options.Options.Create(new AssistantOptions { EnableSystemOneFastPath = true }),
            TimeProvider.System);

        var req = new AgentTurnRequested(
            ConversationId: "c-gate",
            UserEntryId: "u-1",
            AgentHandle: "ino",
            Prompt: "Hello Ino",
            Authority: AgentTurnAuthority.SharedRoomOnly("room"),
            ReplySink: null);

        var result = await pipeline.ExecuteTurnAsync(
            new BrainId("local"),
            getDecisionGate: static () => new CalibratedDecisionGate(),
            getMemory: static () => throw new InvalidOperationException("Memory should not be called for shared room."),
            req,
            [],
            sink: null,
            ct: ct);

        Assert.True(result.Succeeded);
        Assert.Equal("Hello from auto-routed model!", result.Text);
        Assert.NotEqual("calibrated", result.Text);
    }

    private sealed class CalibratedDecisionGate : Neuron, IDecisionGate
    {
        public Task<GiTurnReceipt> EvaluateTurnAsync(string conversationId, string agentHandle, string prompt, CancellationToken ct = default)
            => Task.FromResult(new GiTurnReceipt($"{conversationId}:0", Allowed: true, Reason: "calibrated"));
    }
}
