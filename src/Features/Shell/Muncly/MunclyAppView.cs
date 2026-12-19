using DigitalBrain.Capabilities.Connections;
using DigitalBrain.UI;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.Muncly.Screens;

internal static class MunclyAppView
{
    public static Node Render(
        MunclyAppState state,
        Func<string, FormProps, Node> formChild,
        Func<string, string, Node, Node, double, string, Node> buildCenteredCardShell)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.IsConfiguredEndpoint) { return RenderDisconnected(state, formChild, buildCenteredCardShell); }
        var (windowStatus, windowLabel) = StatusDisplay(state);
        var hasFault = state.ConnectionStatus is ConnectionStatus.Failing or ConnectionStatus.Expired;
        var browser = WebBrowser(state.CurrentUrl, "Muncly CRM", key: "muncly-browser", height: 920, executionMode: "wasm-ui", automationName: "Muncly CRM", chrome: "frameless", embedBlocked: state.EmbedBlocked);
        Node? toolbar = hasFault ? FaultToolbar(windowLabel) : null;
        Node body = hasFault ? VStack(Space.Sm)[FaultCard(state, windowLabel), browser] : browser;
        return AppShell("muncly-shell", null, body, toolbar, null, "Muncly CRM", state.LastTransition, !hasFault, windowStatus, windowLabel, state.CurrentUrl);
    }

    private static Node RenderDisconnected(
        MunclyAppState state,
        Func<string, FormProps, Node> formChild,
        Func<string, string, Node, Node, double, string, Node> buildCenteredCardShell)
    {
        const string settingsIntent = "os://window/settings?section=apps/muncly";
        const string connectionsIntent = "os://window/settings?section=connections";
        var toolbar = AdaptiveToolbar("Muncly CRM", subtitle: "Disconnected — enter your CRM URL and sealed MCP Bearer token", actions:
        [
            StatusPill(state.ConnectionStatus is ConnectionStatus.Failing or ConnectionStatus.Expired ? StatusKind.Error : StatusKind.Idle, state.ConnectionStatus == ConnectionStatus.Disconnected ? "Not connected" : state.ConnectionStatus.ToString()),
            GhostButton("App settings", "settings").Key("muncly:settings").Small().WithIntent(IntentKind.OpenWindow, settingsIntent).ToNode(),
        ], maxVisibleActions: 2, automationName: "Muncly CRM toolbar");
        var form = formChild(MunclyApp.ConnectFormKey, new FormProps([new FormInput("url", "CRM URL", Value: MunclyAppState.DefaultBaseUrl, Placeholder: MunclyAppState.DefaultBaseUrl, MaxLength: 512), new FormInput("token", "MCP Bearer Token", FormFieldKind.Secret, Placeholder: "crm_…")], "Connect Muncly CRM", AutomationName: "Connect Muncly CRM"));
        var card = Card("Connect Muncly CRM", "Bring your Muncly CRM workspace and its tools into your brain. Your token is sealed in your vault; apps only see a reference.").Style(OsMixStyles.Card())[
            VStack(Space.Md)[
                !string.IsNullOrWhiteSpace(state.ConnectionDetail)
                    ? ErrorBoundaryCard("Could not connect to Muncly CRM", state.ConnectionDetail!, detail: $"Endpoint: {state.BaseUrl}", retryLabel: "Retry Connect", retryCommand: Sends(new MunclyConnect(state.BaseUrl)))
                    : Empty("Muncly CRM workspace disconnected", "Enter your CRM endpoint and Bearer token below, or manage MCP permissions in App settings."),
                form,
                OverflowSafeActionRow([
                    GhostButton("App settings", "settings").Key("muncly:connect-settings").Small().WithIntent(IntentKind.OpenWindow, settingsIntent).ToNode(),
                    GhostButton("Connections", "plug").Key("muncly:connections").Small().WithIntent(IntentKind.OpenWindow, connectionsIntent).ToNode(),
                ], maxVisible: 2, automationName: "Muncly CRM settings links")
            ]
        ];
        return buildCenteredCardShell("muncly-shell", "Muncly CRM", toolbar, card, MunclyApp.ConnectCardWidth, state.LastTransition);
    }

    private static Node FaultToolbar(string windowLabel) => AdaptiveToolbar("Muncly CRM", subtitle: windowLabel, actions:
    [
        Button("Reload", Icons.RefreshCw).Key("muncly:reload").Small().Sends(new MunclyReload()).ToNode(),
        GhostButton("App settings", "settings").Key("muncly:fault-settings").Small().WithIntent(IntentKind.OpenWindow, "os://window/settings?section=apps/muncly").ToNode(),
    ], maxVisibleActions: 2, automationName: "Muncly CRM recovery toolbar");

    private static Node FaultCard(MunclyAppState state, string windowLabel) => ErrorBoundaryCard(
        state.ConnectionStatus == ConnectionStatus.Expired ? "Muncly CRM sign-in expired" : "Muncly CRM unreachable",
        state.ConnectionDetail ?? windowLabel,
        detail: $"Endpoint: {state.CurrentUrl}",
        retryLabel: "Reload",
        retryCommand: Sends(new MunclyReload()));

    private static (string Status, string Label) StatusDisplay(MunclyAppState state) => state.ConnectionStatus switch
    {
        ConnectionStatus.Connected => ("ok", $"Connected · {state.ToolCount} MCP tool(s)"),
        ConnectionStatus.Expired => ("error", "Sign-in expired · open App settings"),
        ConnectionStatus.Failing => ("error", string.IsNullOrWhiteSpace(state.ConnectionDetail) ? "Unreachable · open App settings" : $"Unreachable: {state.ConnectionDetail}"),
        _ => ("working", "Connecting…"),
    };
}
