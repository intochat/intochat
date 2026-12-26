using IntoChat.Sdk.UI.Host;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Orleans.Runtime;

namespace IntoChat.Sdk.UI;

public abstract class MasterDetailScreen<TState> : WorkbenchScreenBase<TState>
    where TState : class, new()
{
    protected MasterDetailScreen(IPersistentState<TState> state) : base(state) { }
    protected MasterDetailScreen() { }
    protected static Node BuildMasterDetailShell(
        string shellKey,
        string masterDetailKey,
        string title,
        string subtitle,
        Node master,
        Node detail,
        Node? toolbar = null,
        Node? banner = null,
        double masterWidth = 340,
        string transition = "",
        string windowStatus = "",
        string windowStatusLabel = "")
    {
        var header = new Heading(title, 2, subtitle);
        var split = new SplitPane(master, detail, masterWidth) { ExtentStorageKey = masterDetailKey };
        var body = banner is not null
            ? new Column([header, banner, split]) { Gap = Space.Sm }
            : new Column([header, split]) { Gap = Space.Sm };
        return new AppShellNode(
            shellKey,
            Sidebar: null,
            Body: body,
            Toolbar: toolbar,
            AutomationName: title,
            Transition: transition,
            WindowStatus: windowStatus,
            WindowStatusLabel: windowStatusLabel);
    }
}
