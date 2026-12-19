using DigitalBrain.Neurons;
using DigitalBrain.Tests.Unit.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;
using static DigitalBrain.Tests.Unit.Screens.ScreenSlotFacts;

namespace DigitalBrain.Tests.Unit.Screens;

public sealed class ScreenSlotValidationFacts
{
    [Fact]
    public async Task A_child_refuses_a_command_or_request_whose_caller_is_not_its_parent()
    {
        var stranger = new NeuronId(new BrainId("alice"), "app.slot-parent", "other");
        foreach (var caller in new DigitalBrain.Access.Caller?[] { null, DigitalBrain.Access.Caller.OfKernel(ChildId.Brain), DigitalBrain.Access.Caller.OfKernel(ChildId.Brain, via: stranger) })
        {
            var child = new SlotChildScreen();
            NeuronAttachment.Attach(child, new RecordingContext(ChildId) { Caller = caller });
            await NeuronAttachment.Activate(child, TestContext.Current.CancellationToken);

            var dispatched = await Assert.ThrowsAsync<ActivationRefusedException>(() => child.Dispatch(new Command(".", "slot.ping")));
            var requested = await Assert.ThrowsAsync<ActivationRefusedException>(() => child.Request("slot.ping"));

            Assert.Equal((ControlProps.NotFromParent, ControlProps.NotFromParent), (dispatched.Reason, requested.Reason));
            Assert.Equal(0, child.Current.Count);
        }
    }

    [Fact]
    public async Task Dispatch_awaits_the_child_so_its_failure_reaches_the_caller()
    {
        var (parent, context) = await Attached();
        _ = await Child(context);

        var failed = await Assert.ThrowsAsync<InvalidOperationException>(() => parent.Dispatch(new Command("editor", "slot.boom")));

        Assert.Contains("could not toggle", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_to_unknown_child_is_refused_and_creates_nothing()
    {
        var (parent, context) = await Attached();

        var refused = await Assert.ThrowsAsync<ActivationRefusedException>(() => parent.TestSend(new Command("ghost", "slot.ping")));
        Assert.Equal(ActivationRefusedException.UnknownChild, refused.Reason);
        Assert.Empty(context.Gets);

        await parent.TestShow(parent.Current with { Keys = [] });
        refused = await Assert.ThrowsAsync<ActivationRefusedException>(() => parent.TestSend(new Command("editor", "slot.ping")));
        Assert.Equal(ActivationRefusedException.UnknownChild, refused.Reason);
        Assert.Empty(context.Gets);
    }

    [Fact]
    public async Task Duplicate_slot_keys_in_one_view_throw_at_render()
    {
        var (parent, _) = await Attached();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => parent.TestShow(parent.Current with { Keys = ["a", "a"] }));

        Assert.Contains("'a'", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, (await parent.Read())!.Generation);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("/")]
    public async Task Bad_slot_keys_are_rejected_at_render(string key)
    {
        var (parent, _) = await Attached();

        var error = await Assert.ThrowsAsync<ArgumentException>(() => parent.TestShow(parent.Current with { Keys = [key] }));

        Assert.Contains($"'{key}'", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("editor//b")]
    [InlineData("./editor/../b")]
    [InlineData("..")]
    [InlineData("./.")]
    [InlineData("./")]
    public async Task Bad_send_targets_are_rejected_without_a_get(string target)
    {
        var (parent, context) = await Attached();

        await Assert.ThrowsAsync<ArgumentException>(() => parent.TestSend(new Command(target, "slot.ping")));
        Assert.Empty(context.Gets);
    }

    [Fact]
    public void Child_addresses_cannot_collide_across_parents()
    {
        var brain = new BrainId("alice");
        var outer = new NeuronId(brain, "app.slot-parent", "main");
        var inner = new NeuronId(brain, "app.slot-parent", "main/a");

        Assert.Throws<ArgumentException>(() => ScreenExtensions.ChildAddress(outer, "a/b"));
        Assert.Equal("alice/app.slot-parent/main/a/b", ScreenExtensions.ChildAddress(inner, "b"));
    }
}
