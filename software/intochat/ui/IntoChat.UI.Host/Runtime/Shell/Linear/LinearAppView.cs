using IntoChat.Connector.Linear;
using System.Globalization;
using IntoChat.Capabilities.Connections;
using static IntoChat.UI.Kit;

namespace IntoChat.Modules.Linear.Screens;

internal static class LinearAppView
{
    public const string SettingsIntent = "os://window/settings?section=apps/linear";
    internal const string RevokePath = "Settings > Account > Security & Access > Authorized applications, then Revoke access next to IntoChat";
    internal const string RevokePendingNotice = "IntoChat could not revoke its access to the removed Linear workspace yet and keeps trying. To cut it now, open Linear > " + RevokePath + ".";

    internal static string RevokeByHandNotice(IReadOnlyCollection<string> workspaces)
    {
        var named = workspaces.Where(static w => w.Length > 0).ToArray();
        var which = named.Length == 0 ? "a removed Linear workspace" : $"the removed Linear workspace {string.Join(", ", named)}";
        return $"IntoChat cannot revoke its access to {which} automatically. Revoke it yourself: in that workspace open Linear > {RevokePath}.";
    }

    public static Node RenderDisconnected(LinearAppState state)
    {
        var toolbar = HStack(
            Space.Sm,
            new Heading("Linear", 2, "Not connected â€” sign in with OAuth or enter a personal API key"),
            new Spacer(0),
            new ActionRowNode(
            [
                StatusPill(state.Status is ConnectionStatus.Failing or ConnectionStatus.Expired ? StatusKind.Error : StatusKind.Idle, state.Status.ToString()),
                Kit.Button("App settings", new Intent(IntentKind.OpenWindow, SettingsIntent), ButtonVariant.Ghost, "settings", "linear:settings", small: true),
            ], MaxVisible: 2, AutomationName: "Linear disconnected toolbar"));

        var form = Field("Personal API key", FieldKind.Secret, "lin_api_â€¦", LinearApp.ApiKeyFormKey)
            .Sends(new LinearSubmitApiKey()) with { AutomationName = "Connect Linear with an API key" };
        var card = new Card("Connect Linear", "Sign in once; Ino then follows your issues and can work on them with the Linear twins and tools.",
        [
            VStack(
                Space.Md,
                BuildNoticeCard(state, isDisconnected: true),
                new EmptyStateNode("Linear workspace disconnected", "Connect your Linear workspace to browse issues in Master-Detail and collaborate with Ino."),
                new ActionRowNode(
                [
                    state.SignInUrl is { Length: > 0 } signInUrl
                        ? Kit.Button("Continue to Linear", new Intent(IntentKind.OpenWindow, signInUrl), ButtonVariant.Primary, "external-link", "linear:continue-sign-in")
                        : Kit.Button("Sign in with Linear", new LinearSignIn(), ButtonVariant.Primary, "log-in", "linear:sign-in"),
                    Kit.Button("Connection settings", new Intent(IntentKind.OpenWindow, SettingsIntent), ButtonVariant.Ghost, "settings", "linear:connect-settings"),
                ], MaxVisible: 2, AutomationName: "Linear sign-in actions"),
                new Text("Or use a personal API key from Linear > Settings > Security & access.") { Tone = "muted" },
                form)
        ]);
        return new AppShellNode("linear-shell", Sidebar: null, Toolbar: toolbar, Body: new Column([new Row([new Spacer(0), card, new Spacer(0)]) { Extents = [0, 560, 0] }]) { Padding = 32 }, AutomationName: "Linear");
    }

    public static (Node Toolbar, Node Master, Node Detail, Node? Banner, string Subtitle) BuildConnectedParts(LinearAppState state)
    {
        var issues = state.Issues ?? [];
        var selected = !string.IsNullOrWhiteSpace(state.SelectedIssueId)
            ? issues.FirstOrDefault(i => string.Equals(i.Id, state.SelectedIssueId, StringComparison.OrdinalIgnoreCase)) ?? issues.FirstOrDefault()
            : issues.FirstOrDefault();

        var toolbar = HStack(
            Space.Sm,
            new Heading(state.Workspace ?? "Linear", 2, state.Viewer is { Length: > 0 } viewer ? $"Signed in as {viewer} Â· {issues.Length} issue(s)" : string.Create(CultureInfo.InvariantCulture, $"{issues.Length} issue(s)")),
            new Spacer(0),
            new ActionRowNode(
            [
                StatusPill(StatusKind.Done, $"Connected Â· {issues.Length}"),
                Kit.Button("Sync", new LinearSync(), icon: "refresh-cw", key: "linear:sync", small: true),
                Kit.Button("App settings", new Intent(IntentKind.OpenWindow, SettingsIntent), ButtonVariant.Ghost, "settings", "linear:settings", small: true),
            ], MaxVisible: 3, AutomationName: "Linear workspace actions"));

        var master = BuildMasterNode(issues, selected);
        var detail = BuildDetailNode(state, selected);
        var banner = BuildNoticeCard(state, isDisconnected: false);
        var subtitle = state.SyncedAt is { } syncedAt ? $"Last synced {syncedAt:HH:mm} UTC" : "Connected workspace issues";
        return (toolbar, master, detail, banner, subtitle);
    }

    private static Node BuildMasterNode(LinearIssueSummary[] issues, LinearIssueSummary? selected) => issues.Length == 0
        ? new EmptyStateNode("No recent issue changes", "Sync with Linear to pull recent issues from your connected workspace.", [Kit.Button("Sync now", new LinearSync(), icon: "refresh-cw", key: "linear:empty-sync", small: true)])
        : VStack(Space.Xs, issues.Take(50).Select(issue => (Node)new NavItemNode(
            $"linear:issue:{issue.Id}",
            $"{issue.Identifier} Â· {issue.Title}",
            StateKind(issue.Status) switch { StatusKind.Done => Icons.Check, StatusKind.Working => Icons.LoaderCircle, _ => "circle-dot" },
            issue.Id,
            Selected: selected is not null && string.Equals(selected.Id, issue.Id, StringComparison.OrdinalIgnoreCase),
            Badge: string.IsNullOrWhiteSpace(issue.Status) ? "Issue" : issue.Status,
            Command: Sends(new LinearSelectIssue(issue.Id)),
            Subtitle: issue.Assignee is { Length: > 0 } who ? $"Assigned to {who}" : "Unassigned")).ToArray());

    private static Node BuildDetailNode(LinearAppState state, LinearIssueSummary? selected) => selected is null
        ? new EmptyStateNode("Select an issue", "Choose a Linear issue from the master list to inspect status, assignee, and actions.")
        : VStack(
            Space.Md,
            new Card(selected.Title, selected.Identifier,
            [
                VStack(
                    Space.Sm,
                    HStack(
                        Space.Sm,
                        StatusPill(StateKind(selected.Status), string.IsNullOrWhiteSpace(selected.Status) ? "Issue" : selected.Status),
                        selected.Assignee is { Length: > 0 } who ? new TagPill(who, "neutral", "user") : new TagPill("Unassigned", "neutral")),
                    new DataTable("Linear Issue", ["Field", "Value"],
                    [
                        ["Identifier", selected.Identifier],
                        ["Status", string.IsNullOrWhiteSpace(selected.Status) ? "Open" : selected.Status],
                        ["Assignee", string.IsNullOrWhiteSpace(selected.Assignee) ? "Unassigned" : selected.Assignee],
                        ["Workspace", state.Workspace ?? "Linear"],
                    ]),
                    new ActionRowNode(
                    [
                        .. selected.Url.Length > 0 ? [Kit.Button("Open in Linear", new Intent(IntentKind.OpenWindow, selected.Url), ButtonVariant.Primary, "external-link", $"linear:open:{selected.Id}", small: true)] : Array.Empty<Node>(),
                        Kit.Button("Sync", new LinearSync(), icon: "refresh-cw", key: "linear:detail-sync", small: true),
                        Kit.Button("App settings", new Intent(IntentKind.OpenWindow, SettingsIntent), ButtonVariant.Ghost, "settings", "linear:detail-settings", small: true),
                    ], MaxVisible: 3, AutomationName: "Selected issue actions"))
            ]));

    private static Node? BuildNoticeCard(LinearAppState state, bool isDisconnected)
    {
        if (isDisconnected && state.Status is ConnectionStatus.Failing or ConnectionStatus.Expired)
        {
            return new ErrorBoundaryNode("Linear connection needs attention", state.Notice ?? $"Connection status is {state.Status}. Re-authenticate or check your API key.", $"Connection: {state.ConnectionId ?? "default"}", Kit.Button("Sign in with Linear", new LinearSignIn()));
        }

        if (state.RevokePending) { return new ErrorBoundaryNode("Linear access revocation pending", RevokePendingNotice); }
        if (state.RevokeByHand is { Length: > 0 }) { return new ErrorBoundaryNode("Manual Linear revocation needed", RevokeByHandNotice(state.RevokeByHand)); }
        if (state.Notice is not { Length: > 0 } notice) { return null; }
        return !isDisconnected && (notice.Contains("could not", StringComparison.OrdinalIgnoreCase) || notice.Contains("failed", StringComparison.OrdinalIgnoreCase))
            ? new ErrorBoundaryNode("Linear sync issue", notice, Retry: Kit.Button("Retry Sync", new LinearSync()))
            : new InfoBar("Linear", notice, "neutral");
    }

    private static StatusKind StateKind(string state) => state.ToLowerInvariant() switch
    {
        "done" or "completed" or "canceled" or "cancelled" => StatusKind.Done,
        "in progress" or "in review" or "started" => StatusKind.Working,
        _ => StatusKind.Idle,
    };
}
