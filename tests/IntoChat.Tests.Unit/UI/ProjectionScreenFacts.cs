using System.Text.Json;
using DigitalBrain;
using IntoChat;
using IntoChat.Rules;
using IntoChat.UI;
using Xunit;

namespace IntoChat.Tests.Unit.UI;

public sealed class ProjectionScreenFacts
{
    private sealed record CounterState(int Value = 0);

    private sealed record Increment(int Delta) : Signal;

    private sealed record CounterUpdated(int Value) : Signal;

    private sealed class CounterScreen(NeuronId id) : ProjectionScreen<CounterState>(id)
    {
        protected override string Title => "Counter";

        protected override Decision<CounterState> Decide(CounterState state, Signal signal) => signal switch
        {
            Increment { Delta: <= 0 } => Decision.Refuse<CounterState>(new Rejected("counter.increment", [new Violation("delta", "Delta must be positive.")])),
            Increment { Delta: var d } => Decision.Accept(new CounterState(state.Value + d), new CounterUpdated(state.Value + d)),
            _ => state,
        };

        protected override UiNode Render(CounterState state) => new StackNode(
            Vertical: true,
            [
                new TextNode(state.Value.ToString(), TextRole.Headline),
                new ButtonNode("+1", "counter.increment"),
            ]);
    }

    [Fact]
    public async Task ProcessAsync_emits_domain_events_and_view_published_on_accept()
    {
        var screen = new CounterScreen(new NeuronId(new BrainId("b1"), "screen.counter", "main"));
        var outputs = new List<Signal>();
        await foreach (var s in screen.ProcessAsync(new Signal[] { new Increment(3) }))
        {
            outputs.Add(s);
        }

        Assert.Equal(2, outputs.Count);
        Assert.IsType<CounterUpdated>(outputs[0]);
        var view = Assert.IsType<ViewPublished>(outputs[1]);
        Assert.Equal("Counter", view.Title);
        var json = JsonSerializer.Serialize(view.Root, IntoChatUiJsonContext.Default.UiNode);
        var roundTrip = JsonSerializer.Deserialize(json, IntoChatUiJsonContext.Default.UiNode);
        Assert.IsType<StackNode>(roundTrip);
    }

    [Fact]
    public async Task ProcessAsync_emits_rejected_without_view_on_refusal()
    {
        var screen = new CounterScreen(new NeuronId(new BrainId("b1"), "screen.counter", "main"));
        var outputs = new List<Signal>();
        await foreach (var s in screen.ProcessAsync(new Signal[] { new Increment(0) }))
        {
            outputs.Add(s);
        }

        var rejected = Assert.Single(outputs);
        Assert.IsType<Rejected>(rejected);
    }
}
