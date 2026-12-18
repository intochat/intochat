using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>A list box: it owns the selected item and signals <see cref="SelectionChanged"/>.</summary>
[Neuron("control.listBox"), Publishes(typeof(SelectionChanged))]
public sealed class ListBoxNeuron : ControlNeuron<ListBoxState, ListBoxProps>, IListBoxControl
{
    [On]
    public Task Select(DigitalBrain.UI.Commands.Select command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return SelectId(Props?.SelectedId, State.SelectedId, command.Id, id => State with { SelectedId = id });
    }

    protected override View Render(ListBoxState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new ListBoxView(Key, state.SelectedId));
    }
}
