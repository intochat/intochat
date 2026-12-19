using DigitalBrain.Neurons;
using DigitalBrain.Tests.Unit.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;

namespace DigitalBrain.Tests.Unit.Screens;

public sealed record SlotParentState
{
    public int Pings { get; init; }
    public string[] Keys { get; init; } = ["editor"];
}

[Signal("slot.ping")]
public sealed record Ping : Signal;

[Signal("slot.boom")]
public sealed record Boom : Signal;

[Neuron("app.slot-grandparent")]
public sealed class SlotGrandparentScreen : Screen<SampleCounterState>
{
    protected override View Render(SampleCounterState state) => new("Grandparent", new Column([Child<SlotParentScreen>("mid")]));
}

[Neuron("app.slot-child")]
public sealed class SlotChildScreen : Screen<SampleCounterState>
{
    protected override View Render(SampleCounterState state) => new("Child", new Heading($"Pings: {state.Count}"));

    [On]
    public Task When(Ping signal) => Show(State with { Count = State.Count + 1 });

    [On]
    public Task When(Boom signal) => throw new InvalidOperationException($"{Alias} could not toggle");

    public SampleCounterState Current => State;
}

[Neuron("app.slot-parent")]
public sealed class SlotParentScreen : Screen<SlotParentState>
{
    protected override View Render(SlotParentState state)
        => new("Parent", new Column([new Heading($"Pings: {state.Pings}"), .. state.Keys.Select(k => (Node)Child<SlotChildScreen>(k))]));

    [On]
    public Task When(Ping signal) => Show(State with { Pings = State.Pings + 1 });

    public Task TestSend(Command command) => Send(command);
    public Task TestShow(SlotParentState next) => Show(next);
    public SlotParentState Current => State;
}

public sealed class ScreenSlotFacts
{
    internal static readonly NeuronId ParentId = new(new BrainId("alice"), "app.slot-parent", "main");
    internal static readonly NeuronId ChildId = new(new BrainId("alice"), "app.slot-child", ScreenExtensions.ChildAddress(ParentId, "editor"));

    internal static async Task<(SlotParentScreen Parent, RecordingContext Context)> Attached()
    {
        var parent = new SlotParentScreen();
        var context = new RecordingContext(ParentId);
        NeuronAttachment.Attach(parent, context);
        await NeuronAttachment.Activate(parent, TestContext.Current.CancellationToken);
        return (parent, context);
    }

    internal static async Task<SlotChildScreen> Child(RecordingContext context)
    {
        var child = new SlotChildScreen();
        NeuronAttachment.Attach(child, new RecordingContext(ChildId) { Caller = DigitalBrain.Access.Caller.OfKernel(ChildId.Brain, via: ParentId) });
        await NeuronAttachment.Activate(child, TestContext.Current.CancellationToken);
        context.Neurons[ChildId] = child;
        return child;
    }

    [Fact]
    public async Task Slot_names_child_under_parent()
    {
        var (parent, context) = await Attached();
        var view = await parent.Read();

        Assert.NotNull(view);
        Assert.Equal("alice/app.slot-parent/main/editor", ChildId.Key);
        Assert.Contains(ChildId.ToString(), view.View.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("\"refKind\":\"child\"", view.View.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("\"refKind\":\"slot\"", view.View.GetRawText(), StringComparison.Ordinal);
        Assert.Empty(context.Gets);
    }

    [Fact]
    public async Task Send_to_dot_runs_own_request()
    {
        var (parent, _) = await Attached();

        await parent.TestSend(new Command(".", "slot.ping"));

        Assert.Equal(1, parent.Current.Pings);
    }

    [Fact]
    public async Task Send_to_child_runs_child_request()
    {
        var (parent, context) = await Attached();
        var child = await Child(context);

        await parent.TestSend(new Command("./editor", "slot.ping"));
        await parent.TestSend(new Command("editor", "slot.ping"));

        Assert.Equal(2, child.Current.Count);
        Assert.Equal([ChildId, ChildId], context.Gets);
    }

    [Fact]
    public async Task Dispatch_routes_through_the_parent_gate()
    {
        var (parent, context) = await Attached();
        var child = await Child(context);

        await parent.Dispatch(new Command("editor", "slot.ping"));
        var refused = await Assert.ThrowsAsync<ActivationRefusedException>(() => parent.Dispatch(new Command("ghost", "slot.ping")));

        Assert.Equal(1, child.Current.Count);
        Assert.Equal(ActivationRefusedException.UnknownChild, refused.Reason);
        Assert.Equal([ChildId], context.Gets);
    }

    [Fact]
    public async Task Dispatch_with_a_key_path_reaches_the_grandchild_hop_by_hop()
    {
        var grandId = new NeuronId(new BrainId("alice"), "app.slot-grandparent", "main");
        var midId = new NeuronId(new BrainId("alice"), "app.slot-parent", ScreenExtensions.ChildAddress(grandId, "mid"));
        var leafId = new NeuronId(new BrainId("alice"), "app.slot-child", ScreenExtensions.ChildAddress(midId, "editor"));
        var (grand, grandContext, midContext, leaf) = await AttachChainAsync(grandId, midId, leafId);

        await grand.Dispatch(new Command("mid/editor", "slot.ping"));
        Assert.Equal(1, leaf.Current.Count);

        var refused = await Assert.ThrowsAsync<ActivationRefusedException>(() => grand.Dispatch(new Command("ghost/editor", "slot.ping")));
        Assert.Equal(ActivationRefusedException.UnknownChild, refused.Reason);
        refused = await Assert.ThrowsAsync<ActivationRefusedException>(() => grand.Dispatch(new Command("mid/ghost", "slot.ping")));
        Assert.Equal(ActivationRefusedException.UnknownChild, refused.Reason);
        Assert.Equal([midId, midId], grandContext.Gets);
        Assert.Equal([leafId], midContext.Gets);
    }

    private static async Task<(SlotGrandparentScreen, RecordingContext, RecordingContext, SlotChildScreen)> AttachChainAsync(
        NeuronId grandId, NeuronId midId, NeuronId leafId)
    {
        var ct = TestContext.Current.CancellationToken;
        var grand = new SlotGrandparentScreen();
        var grandContext = new RecordingContext(grandId);
        NeuronAttachment.Attach(grand, grandContext);
        await NeuronAttachment.Activate(grand, ct);
        var mid = new SlotParentScreen();
        var midContext = new RecordingContext(midId) { Caller = DigitalBrain.Access.Caller.OfKernel(midId.Brain, via: grandId) };
        NeuronAttachment.Attach(mid, midContext);
        await NeuronAttachment.Activate(mid, ct);
        grandContext.Neurons[midId] = mid;
        var leaf = new SlotChildScreen();
        NeuronAttachment.Attach(leaf, new RecordingContext(leafId) { Caller = DigitalBrain.Access.Caller.OfKernel(leafId.Brain, via: midId) });
        await NeuronAttachment.Activate(leaf, ct);
        midContext.Neurons[leafId] = leaf;
        return (grand, grandContext, midContext, leaf);
    }
}
