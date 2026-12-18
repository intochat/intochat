using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>A combo box: it owns the selected option and signals <see cref="SelectionChanged"/>.</summary>
[Neuron("control.comboBox"), Publishes(typeof(SelectionChanged))]
public sealed class ComboBoxNeuron : ControlNeuron<ComboBoxState, ComboBoxProps>, IComboBoxControl
{
    [On]
    public Task Select(DigitalBrain.UI.Commands.Select command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return SelectId(Props?.SelectedId, State.SelectedId, command.Id, id => State with { SelectedId = id });
    }

    protected override View Render(ComboBoxState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new ComboBoxView(Key, state.SelectedId));
    }
}
