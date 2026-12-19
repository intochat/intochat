using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using TreeViewNode = DigitalBrain.UI.Controls.TreeView;

namespace IntoChat.OS.Modules.UI.Controls;

[Neuron("control.comboBox"), Publishes(typeof(SelectionChanged))]
public sealed class ComboBoxNeuron : ControlNeuron<ComboBoxState, ComboBoxProps>, IComboBoxControl
{
    [On]
    public Task Select(Select command)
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

[Neuron("control.listBox"), Publishes(typeof(SelectionChanged))]
public sealed class ListBoxNeuron : ControlNeuron<ListBoxState, ListBoxProps>, IListBoxControl
{
    [On]
    public Task Select(Select command)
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

[Neuron("control.tabStrip"), Publishes(typeof(SelectionChanged))]
public sealed class TabStripNeuron : ControlNeuron<TabStripState, TabStripProps>, ITabStripControl
{
    [On]
    public Task Select(Select command)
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

[Neuron("control.searchBox"), Publishes(typeof(Searched))]
public sealed class SearchBoxNeuron : ControlNeuron<SearchBoxState, SearchBoxProps>, ISearchBoxControl
{
    [On]
    public Task Search(Search command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var next = command.Value ?? string.Empty;
        if (Props?.Value is not null) { return Publish(new Searched(next)); }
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

[Neuron("control.form"), Publishes(typeof(Submitted))]
public sealed class FormNeuron : ControlNeuron<FormState, FormProps>, IFormControl
{
    [On]
    public Task Submit(Submit command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var props = Props;
        var all = new Dictionary<string, string>(State.Values, StringComparer.Ordinal);
        foreach (var field in props?.Fields ?? []) { if (field.Value is { } value) { all[field.Key] = value; } }
        foreach (var (key, value) in command.Values) { all[key] = value; }
        var submitted = new Submitted(all, command.SecretRefs is { Count: > 0 } refs ? new Dictionary<string, string>(refs, StringComparer.Ordinal) : null);
        return props?.Fields.Any(field => field.Value is not null) == true
            ? Publish(submitted)
            : Show(State with { Values = all }, submitted);
    }

    protected override View Render(FormState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new FormView(Key, [.. state.Values.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => new FormValue(e.Key, e.Value))]));
    }
}

[Neuron("control.tree"), Publishes(typeof(SelectionChanged)), Publishes(typeof(NodeExpanded))]
public sealed class TreeNeuron : ControlNeuron<TreeState, TreeProps>, ITreeControl
{
    [On]
    public Task Select(Select command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        if (Props?.SelectedId is not null) { return Publish(new SelectionChanged(command.Id)); }
        return command.Id == State.SelectedId ? Task.CompletedTask : Show(State with { SelectedId = command.Id }, new SelectionChanged(command.Id));
    }

    [On]
    public Task ExpandNode(ExpandNode command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        var expanded = new NodeExpanded(command.Id, command.IsExpanded);
        if (Props?.ExpandedIds is not null) { return Publish(expanded); }
        if (State.ExpandedIds.Contains(command.Id, StringComparer.Ordinal) == command.IsExpanded) { return Task.CompletedTask; }
        IReadOnlyList<string> next = command.IsExpanded ? [.. State.ExpandedIds, command.Id] : [.. State.ExpandedIds.Where(id => id != command.Id)];
        return Show(State with { ExpandedIds = next }, expanded);
    }

    protected override View Render(TreeState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new TreeViewNode(Key, state.SelectedId, state.ExpandedIds));
    }
}
