using System.Globalization;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.UI;
using IntoChat.OS.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Modules.Linear.Screens;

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

    public static Node RenderDisconnected(LinearAppState state, Func<string, FormProps, Node> formBuilder)
    {
        var toolbar = AdaptiveToolbar(
            "Linear",
            subtitle: "Not connected — sign in with OAuth or enter a personal API key",
            actions:
            [
                StatusPill(state.Status is ConnectionStatus.Failing or ConnectionStatus.Expired ? StatusKind.Error : StatusKind.Idle, state.Status.ToString()),
                GhostButton("App settings", "settings").Key("linear:settings").Small().WithIntent(IntentKind.OpenWindow, SettingsIntent).ToNode(),
            ],
            maxVisibleActions: 2,
            automationName: "Linear disconnected toolbar");

        var form = formBuilder(LinearApp.ApiKeyFormKey, new FormProps([new FormInput("apiKey", "Personal API key", FormFieldKind.Secret, Placeholder: "lin_api_…")], "Connect with API key", AutomationName: "Connect Linear with an API key"));
        var card = Card("Connect Linear", "Sign in once; Ino then follows your issues and can work on them with the Linear twins and tools.")
            .Style(OsMixStyles.Card())[
            VStack(Space.Md)[
                BuildNoticeCard(state, isDisconnected: true),
                Empty("Linear workspace disconnected", "Connect your Linear workspace to browse issues in Master-Detail and collaborate with Ino."),
                OverflowSafeActionRow(
                [
                    state.SignInUrl is { Length: > 0 } signInUrl
                        ? PrimaryButton("Continue to Linear", "external-link").Key("linear:continue-sign-in").WithIntent(IntentKind.OpenWindow, signInUrl).ToNode()
                        : PrimaryButton("Sign in with Linear", "log-in").Key("linear:sign-in").Sends(new LinearSignIn()).ToNode(),
                    GhostButton("Connection settings", "settings").Key("linear:connect-settings").WithIntent(IntentKind.OpenWindow, SettingsIntent).ToNode(),
                ], maxVisible: 2, automationName: "Linear sign-in actions"),
                MutedText("Or use a personal API key from Linear > Settings > Security & access."),
                form
            ]
        ];
        return AppShell("linear-shell", sidebar: null, toolbar: toolbar, body: new Column([new Row([FlexSpacer(), card, FlexSpacer()]) { Extents = [0, 560, 0] }]) { Padding = 32 }, automationName: "Linear", transition: state.LastTransition);
    }

    public static (Node Toolbar, Node Master, Node Detail, Node? Banner, string Subtitle) BuildConnectedParts(LinearAppState state)
    {
        var issues = state.Issues ?? [];
        var selected = !string.IsNullOrWhiteSpace(state.SelectedIssueId)
            ? issues.FirstOrDefault(i => string.Equals(i.Id, state.SelectedIssueId, StringComparison.OrdinalIgnoreCase)) ?? issues.FirstOrDefault()
            : issues.FirstOrDefault();

        var toolbar = AdaptiveToolbar(
            state.Workspace ?? "Linear",
            subtitle: state.Viewer is { Length: > 0 } viewer ? $"Signed in as {viewer} · {issues.Length} issue(s)" : string.Create(CultureInfo.InvariantCulture, $"{issues.Length} issue(s)"),
            actions:
            [
                StatusPill(StatusKind.Done, $"Connected · {issues.Length}"),
                Button("Sync", "refresh-cw").Key("linear:sync").Small().Sends(new LinearSync()).ToNode(),
                GhostButton("App settings", "settings").Key("linear:settings").Small().WithIntent(IntentKind.OpenWindow, SettingsIntent).ToNode(),
            ],
            maxVisibleActions: 3,
            automationName: "Linear workspace actions");

        var master = BuildMasterNode(issues, selected);
        var detail = BuildDetailNode(state, selected);
        var banner = BuildNoticeCard(state, isDisconnected: false);
        var subtitle = state.SyncedAt is { } syncedAt ? $"Last synced {syncedAt:HH:mm} UTC" : "Connected workspace issues";
        return (toolbar, master, detail, banner, subtitle);
    }

    private static Node BuildMasterNode(LinearIssueSummary[] issues, LinearIssueSummary? selected) => issues.Length == 0
        ? Empty("No recent issue changes", "Sync with Linear to pull recent issues from your connected workspace.", Button("Sync now", "refresh-cw").Key("linear:empty-sync").Small().Sends(new LinearSync()).ToButton())
        : VStack(Space.Xs, issues.Take(50).Select(issue => NavItem(
            key: $"linear:issue:{issue.Id}",
            label: $"{issue.Identifier} · {issue.Title}",
            icon: StateKind(issue.Status) switch { StatusKind.Done => Icons.Check, StatusKind.Working => Icons.LoaderCircle, _ => "circle-dot" },
            action: issue.Id,
            selected: selected is not null && string.Equals(selected.Id, issue.Id, StringComparison.OrdinalIgnoreCase),
            badge: string.IsNullOrWhiteSpace(issue.Status) ? "Issue" : issue.Status,
            command: Sends(new LinearSelectIssue(issue.Id)),
            subtitle: issue.Assignee is { Length: > 0 } who ? $"Assigned to {who}" : "Unassigned")).ToArray());

    private static Node BuildDetailNode(LinearAppState state, LinearIssueSummary? selected) => selected is null
        ? Empty("Select an issue", "Choose a Linear issue from the master list to inspect status, assignee, and actions.")
        : VStack(
            Space.Md,
            Card(selected.Title, selected.Identifier).Style(OsMixStyles.Card())[
                VStack(
                    Space.Sm,
                    HStack(Space.Sm)[
                        StatusPill(StateKind(selected.Status), string.IsNullOrWhiteSpace(selected.Status) ? "Issue" : selected.Status),
                        selected.Assignee is { Length: > 0 } who ? new TagPill(who, "neutral", "user") : new TagPill("Unassigned", "neutral")
                    ],
                    RecordCard("Linear Issue", selected.Title,
                    [
                        new("Identifier", selected.Identifier),
                        new("Status", string.IsNullOrWhiteSpace(selected.Status) ? "Open" : selected.Status),
                        new("Assignee", string.IsNullOrWhiteSpace(selected.Assignee) ? "Unassigned" : selected.Assignee),
                        new("Workspace", state.Workspace ?? "Linear"),
                    ]),
                    OverflowSafeActionRow(
                    [
                        .. selected.Url.Length > 0 ? [PrimaryButton("Open in Linear", "external-link").Key($"linear:open:{selected.Id}").Small().WithIntent(IntentKind.OpenWindow, selected.Url).ToNode()] : Array.Empty<Node>(),
                        Button("Sync", "refresh-cw").Key("linear:detail-sync").Small().Sends(new LinearSync()).ToNode(),
                        GhostButton("App settings", "settings").Key("linear:detail-settings").Small().WithIntent(IntentKind.OpenWindow, SettingsIntent).ToNode(),
                    ], maxVisible: 3, automationName: "Selected issue actions"))
            ].ToNode());

    private static Node? BuildNoticeCard(LinearAppState state, bool isDisconnected)
    {
        if (isDisconnected && state.Status is ConnectionStatus.Failing or ConnectionStatus.Expired)
        {
            return ErrorBoundaryCard("Linear connection needs attention", state.Notice ?? $"Connection status is {state.Status}. Re-authenticate or check your API key.", detail: $"Connection: {state.ConnectionId ?? "default"}", retryLabel: "Sign in with Linear", retryCommand: Sends(new LinearSignIn()));
        }

        if (state.RevokePending) { return ErrorBoundaryCard("Linear access revocation pending", RevokePendingNotice); }
        if (state.RevokeByHand is { Length: > 0 }) { return ErrorBoundaryCard("Manual Linear revocation needed", RevokeByHandNotice(state.RevokeByHand)); }
        if (state.Notice is not { Length: > 0 } notice) { return null; }
        return !isDisconnected && (notice.Contains("could not", StringComparison.OrdinalIgnoreCase) || notice.Contains("failed", StringComparison.OrdinalIgnoreCase))
            ? ErrorBoundaryCard("Linear sync issue", notice, retryLabel: "Retry Sync", retryCommand: Sends(new LinearSync()))
            : Banner("Linear", notice, tone: "neutral");
    }

    private static StatusKind StateKind(string state) => state.ToLowerInvariant() switch
    {
        "done" or "completed" or "canceled" or "cancelled" => StatusKind.Done,
        "in progress" or "in review" or "started" => StatusKind.Working,
        _ => StatusKind.Idle,
    };
}
