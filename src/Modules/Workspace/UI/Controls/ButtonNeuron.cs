/*
# Button control

A control neuron: a button a person clicks. It increments its click counter and signals Clicked(Key).
Its label, tone, icon, enabled and accessible name are props its parent writes on the child node; the parent refuses commands while disabled.
*/
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>A button control: it increments its click counter and signals <see cref="Clicked"/>.</summary>
[Neuron("control.button"), Publishes(typeof(Clicked))]
public sealed class ButtonNeuron : ControlNeuron<ButtonState, ButtonProps>, IButtonControl
{
    [On]
    public Task Click(Click command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Show(State with { ClickCount = State.ClickCount + 1 }, new Clicked(Key));
    }

    protected override View Render(ButtonState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new ButtonView(Key, state.ClickCount));
    }
}
