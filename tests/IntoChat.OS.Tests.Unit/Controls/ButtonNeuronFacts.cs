using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Modules.UI.Controls;

namespace IntoChat.OS.Apps.Tests.Unit.Controls;

public sealed class ButtonNeuronFacts
{
    [Fact]
    public async Task Click_increments_click_count_and_signals_Clicked_with_key()
    {
        await using var button = new ControlHarness(typeof(ButtonNeuron), key: "send");

        await button.Send(new Click());
        await button.Send(new Click());

        Assert.Equal([new Clicked("send"), new Clicked("send")], button.Published());
        Assert.Equal(new ButtonView("send", 2), await button.Drawn<ButtonView>());
    }

    [Fact]
    public async Task It_draws_its_key_and_click_count()
    {
        await using var button = new ControlHarness(typeof(ButtonNeuron), key: "submit", state: new ButtonState { ClickCount = 4 });

        var drawn = await button.Drawn<ButtonView>();

        Assert.Equal(new ButtonView("submit", 4), drawn);
    }
}
