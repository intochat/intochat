using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;

namespace IntoChat.OS.Modules.UI.Controls;

public abstract class ControlNeuron<TState, TProps> : Screen<TState>, IControl<TProps> where TState : class, new() where TProps : ControlProps
{
    protected string Key => ControlKeys.Of(Id);

    protected TProps? Props => CommandProps is { } json ? (TProps?)RuntimeProtocol.Deserialize(json, typeof(TProps)) : null;

    private protected Task SetOn(bool? controlled, bool current, bool next, Func<bool, TState> store)
        => controlled is not null ? Publish(new Toggled(next))
            : next == current ? Task.CompletedTask : Show(store(next), new Toggled(next));

    private protected Task SelectId(string? controlled, string? current, string next, Func<string, TState> store)
        => controlled is not null ? Publish(new SelectionChanged(next))
            : next == current ? Task.CompletedTask : Show(store(next), new SelectionChanged(next));
}
