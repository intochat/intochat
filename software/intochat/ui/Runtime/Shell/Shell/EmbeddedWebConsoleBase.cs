using IntoChat.Sdk.UI.Rules;
using System.Reflection;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Orleans.Runtime;

namespace IntoChat.Software.UI.Runtime.Shell.Shell;

internal abstract class EmbeddedWebConsoleBase<TState> : Screen<TState>
    where TState : class, new()
{
    protected EmbeddedWebConsoleBase(IPersistentState<TState> state) : base(state) { }
    protected EmbeddedWebConsoleBase() { }

    protected virtual string Title => GetType().GetCustomAttribute<ScreenAttribute>(inherit: false)?.Title ?? GetType().Name;
    protected abstract Node RenderNode(TState state);
    protected sealed override View Render(TState state) => new(Title, RenderNode(state));

    public View PreviewView(TState state) => Preview(state);
    protected Task<bool> ApplyDecisionAsync(Decision<TState> decision) => Apply(decision);

    protected T? TryNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && this.HasContract(type) ? Brain.Get<T>(key) : null;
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
        var browser = new WebBrowser(
            browserKey,
            url,
            Title: title,
            Height: 920,
            ExecutionMode: executionMode,
            AutomationName: title,
            Chrome: "frameless");

        return new AppShellNode(
            shellKey,
            Sidebar: null,
            Body: browser,
            Toolbar: toolbar,
            Inspector: null,
            AutomationName: title,
            Transition: transition,
            EdgeToEdge: true);
    }

    protected static Node BuildCenteredCardShell(
        string shellKey,
        string title,
        Node? toolbar,
        Node card,
        double maxWidth = 620,
        string transition = "")
        => new AppShellNode(
            shellKey,
            Sidebar: null,
            Body: new Column([new Row([new Spacer(0), card, new Spacer(0)]) { Extents = [0, maxWidth, 0] }]) { Padding = 32 },
            Toolbar: toolbar,
            Inspector: null,
            AutomationName: title,
            Transition: transition);
}