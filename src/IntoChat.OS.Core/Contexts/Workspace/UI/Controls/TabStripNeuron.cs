using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>A tab strip: it owns the selected tab and signals <see cref="SelectionChanged"/>.</summary>
[Neuron("control.tabStrip"), Publishes(typeof(SelectionChanged))]
public sealed class TabStripNeuron : ControlNeuron<TabStripState, TabStripProps>, ITabStripControl
{
    [On]
    public Task Select(DigitalBrain.UI.Commands.Select command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return SelectId(Props?.SelectedId, State.SelectedId, command.Id, id => State with { SelectedId = id });
    }

    protected override View Render(TabStripState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new TabStripView(Key, state.SelectedId));
    }
}
