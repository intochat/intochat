using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>A kanban board: it owns the selected card and signals <see cref="SelectionChanged"/> and <see cref="CardMoved"/>.</summary>
[Neuron("control.kanban"), Publishes(typeof(SelectionChanged)), Publishes(typeof(CardMoved))]
public sealed class KanbanNeuron : ControlNeuron<KanbanState, KanbanProps>, IKanbanControl
{
    [On]
    public Task Select(DigitalBrain.UI.Commands.Select command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        if (Props?.SelectedCardId is not null) { return Publish(new SelectionChanged(command.Id)); }
        return command.Id == State.SelectedCardId ? Task.CompletedTask : Show(State with { SelectedCardId = command.Id }, new SelectionChanged(command.Id));
    }

    [On]
    public Task MoveCard(MoveCard command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.CardId);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.ColumnId);
        ArgumentOutOfRangeException.ThrowIfNegative(command.Index, nameof(command));
        return Publish(new CardMoved(command.CardId, command.ColumnId, command.Index));
    }

    protected override View Render(KanbanState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new KanbanView(Key, state.SelectedCardId));
    }
}
