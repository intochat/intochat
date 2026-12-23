using System.Reflection;
using IntoChat.Contracts;
using IntoChat.Rules;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps;

public abstract class EmbeddedWebConsoleBase<TState> : Screen<TState>
    where TState : class, new()
{
    protected virtual string Title => GetType().GetCustomAttribute<ScreenAttribute>(inherit: false)?.Title ?? GetType().Name;
    protected abstract Node RenderNode(TState state);
    protected sealed override View Render(TState state) => new(Title, RenderNode(state));

    public View PreviewView(TState state) => Preview(state);
    protected Task<bool> ApplyDecisionAsync(Decision<TState> decision) => Apply(decision);

    protected T? TryNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    protected static Node RenderEmbeddedSurface(
        string shellKey,
        string browserKey,
        string title,
        string url,
        Node? toolbar = null,
        string transition = "",
        string executionMode = "wasm-ui")
    {
        var browser = WebBrowser(
            url,
            title,
            key: browserKey,
            height: 920,
            executionMode: executionMode,
            automationName: title,
            chrome: "frameless");

        return AppShell(
            shellKey,
            sidebar: null,
            body: browser,
            toolbar: toolbar,
            inspector: null,
            automationName: title,
            transition: transition,
            edgeToEdge: true);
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
