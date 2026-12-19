using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps;

public abstract class EmbeddedWebConsoleBase<TState> : EmbeddedWebApp<TState>
    where TState : class, new()
{
    protected T? TryNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    protected static Node BuildCenteredCardShell(
        string shellKey,
        string title,
        Node? toolbar,
        Node card,
        double maxWidth = 620,
        string transition = "")
        => AppShell(
            shellKey,
            sidebar: null,
            body: new Column([new Row([FlexSpacer(), card, FlexSpacer()]) { Extents = [0, maxWidth, 0] }]) { Padding = 32 },
            toolbar: toolbar,
            inspector: null,
            automationName: title,
            transition: transition);
}
