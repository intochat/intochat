using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Agents;

public sealed class AgentAskNeuronFacts
{
    [Fact]
    public void NormalizeToolSourcesQualifiesConnectionKeysAndDeduplicates()
    {
        var normalized = AgentAskNeuron.NormalizeToolSources(
            ["connection/mcp/linear", "  connection/mcp/linear  ", "owner/connection/mcp/github", "", "   "],
            "owner");

        Assert.Equal(["owner/connection/mcp/linear", "owner/connection/mcp/github"], normalized);
    }

    [Fact]
    public async Task AskWithUnavailableToolSourcesFallsBackCleanlyAndStaysIdempotent()
    {
        var inference = new RecordingInference();
        using var provider = new ServiceCollection().AddSingleton<IModelInference>(inference).BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = provider);
        os.Register<AgentAskNeuron>();

        var brain = new BrainId("owner");
        var id = new NeuronId(brain, "ai.ask", "scrum-ask-1");
        var ask = os.Get<IAgentAsk>(id);

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            var first = await ask.Ask(
                "You are a Scrum Master.",
                "What is blocking ENG-2?",
                model: "test/model",
                toolSources: ["connection/mcp/linear"]);
            var second = await ask.Ask(
                "You are a Scrum Master.",
                "Different question under same key",
                model: "test/model",
                toolSources: ["connection/mcp/linear"]);

            Assert.Equal("Answer: What is blocking ENG-2?", first);
            Assert.Equal(first, second);
            Assert.Equal(1, inference.Calls);
        }
    }

    private sealed class RecordingInference : IModelInference
    {
        public int Calls { get; private set; }

        public bool HasProfile(string name) => false;

        public Task<InferenceResult> Generate(InferenceRequest request, ModelId? model = null, CancellationToken ct = default, string? brainId = null)
        {
            Calls++;
            var question = request.Messages.Last(m => m.Role == "user").Content.OfType<AiText>().First().Text;
            return Task.FromResult(new InferenceResult(
                [new AiMessage("assistant", [new AiText($"Answer: {question}")])],
                "stop",
                null,
                "test",
                "test"));
        }

        public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, ModelId? model = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default, string? brainId = null)
        {
            var result = await Generate(request, model, ct, brainId);
            var text = result.Messages[0].Content.OfType<AiText>().First().Text;
            yield return new InferenceUpdate("assistant", [new AiText(text)], "stop", null, "test", "test", null);
        }

        public Task<ModelDescriptor> Describe(ModelSelection? model = null, ModelId? explicitModel = null, CancellationToken ct = default, string? brainId = null)
            => throw new NotSupportedException();
    }
}
