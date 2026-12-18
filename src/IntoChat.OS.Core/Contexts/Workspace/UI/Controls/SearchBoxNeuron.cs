using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>A search box control neuron: owns its query text and signals <see cref="Searched"/>.</summary>
[Neuron("control.searchBox"), Publishes(typeof(Searched))]
public sealed class SearchBoxNeuron : ControlNeuron<SearchBoxState, SearchBoxProps>, ISearchBoxControl
{
    [On]
    public Task Search(Search command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var next = command.Value ?? string.Empty;
        if (Props?.Value is not null)
        {
            return Publish(new Searched(next));
        }

        return string.Equals(State.Query, next, StringComparison.Ordinal)
            ? Task.CompletedTask
            : Show(State with { Query = next }, new Searched(next));
    }

    protected override View Render(SearchBoxState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new SearchBoxView(Key, state.Query));
    }
}
