using DigitalBrain.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps;

public abstract class MasterDetailScreen<TState> : WorkbenchScreenBase<TState>
    where TState : class, new()
{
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
        var body = MasterDetail(
            key: masterDetailKey,
            title: title,
            subtitle: subtitle,
            master: master,
            detail: detail,
            banner: banner,
            masterWidth: masterWidth,
            automationName: title);
        return AppShell(
            shellKey,
            sidebar: null,
            body: body,
            toolbar: toolbar,
            automationName: title,
            transition: transition,
            windowStatus: windowStatus,
            windowStatusLabel: windowStatusLabel);
    }
}
