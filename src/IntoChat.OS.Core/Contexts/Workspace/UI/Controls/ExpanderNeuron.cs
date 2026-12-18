using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>An expander: it owns whether its content is shown and signals <see cref="Expanded"/>.</summary>
[Neuron("control.expander"), Publishes(typeof(Expanded))]
public sealed class ExpanderNeuron : ControlNeuron<ExpanderState, ExpanderProps>, IExpanderControl
{
    [On]
    public Task Expand(Expand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.IsExpanded == State.IsExpanded
            ? Task.CompletedTask
            : Show(State with { IsExpanded = command.IsExpanded }, new Expanded(command.IsExpanded));
    }

    protected override View Render(ExpanderState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new ExpanderView(Key, state.IsExpanded));
    }
}
