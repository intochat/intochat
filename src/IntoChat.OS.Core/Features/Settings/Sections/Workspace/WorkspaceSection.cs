using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Host.Visuals;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

/// <summary>People, notifications and keyboard shortcuts: the workspace half of Settings.</summary>
internal sealed class WorkspaceSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["team", "notifications", "keyboard"];

    public Node Render(string pageId, SettingsContext context) => pageId switch
    {
        "team" => SettingsPageRenderer.Render(TeamPage(context), context),
        "notifications" => SettingsPageRenderer.Render(NotificationsPage(context), context),
        _ => SettingsPageRenderer.Render(KeyboardPage(), context),
    };

    private static SettingsPageModel TeamPage(SettingsContext context)
    {
        var state = context.App.Workspace;
        var subPage = context.App.SubPage;
        if (!string.IsNullOrWhiteSpace(subPage))
        {
            return PersonPage(state, subPage);
        }

        var roster = state.TeamRoster ?? [];
        IReadOnlyList<string>[] memberRows =
        [
            [state.DisplayName, "Owner", "Active"],
            .. roster.Select(static friend =>
            {
                var label = string.IsNullOrWhiteSpace(friend.Name) ? $"@{friend.Account.Value}" : $"{friend.Name} (@{friend.Account.Value})";
                return (IReadOnlyList<string>)[label, "Friend", "Verified"];
            }),
        ];

        var rosterActions = roster.Select(static friend => SoftButton(
                string.IsNullOrWhiteSpace(friend.Name) ? $"Manage @{friend.Account.Value}" : $"Manage {friend.Name}", "user")
            .Key($"team:person:{friend.Account.Value}")
            .Small()
            .Sends(new SettingsNavigate("team", friend.Account.Value))
            .ToNode()).ToArray();

        var codeRows = new List<SettingsRowModel>
        {
            new("team:actions", "Invitations & codes",
                Below: _ => OverflowSafeActionRow(
                [
                    PrimaryButton("Create 24-hour invite code", "key-round")
                        .Key("team:mint-code")
                        .Small()
                        .Sends(new SettingsMintFriendCode())
                        .ToNode(),
                    SoftButton("Invite teammate", "user-plus")
                        .Key("team:invite")
                        .Small()
                        .Sends(new SettingsNavigate("team", "", "invite"))
                        .ToNode(),
                    SoftButton("Inspect owner grants", "shield-check")
                        .Key("team:owner-grants")
                        .Small()
                        .Sends(new SettingsNavigate("team", "owner"))
                        .ToNode(),
                ], maxVisible: 3, automationName: "Team invitation actions")),
            new("team:handle-lookup", "Look up @handle",
                Below: _ => SettingsControls.FriendHandleForm()),
            new("team:redeem-code", "Enter invite code",
                Below: _ => SettingsControls.FriendRedeemForm()),
        };
        if (!string.IsNullOrWhiteSpace(state.ActiveFriendCode))
        {
            codeRows.Add(new SettingsRowModel("team:friend-code", "Active 24-hour invite code",
                Custom: new SettingsCustomField(ctx => Banner("Active 24-hour invite code", ctx.App.Workspace.ActiveFriendCode ?? "", tone: "done"))));
        }
        if (!string.IsNullOrWhiteSpace(state.HandleLookupResult))
        {
            codeRows.Add(new SettingsRowModel("team:lookup-result", "Lookup", $"Lookup: {state.HandleLookupResult}"));
        }

        var membersSectionRows = new List<SettingsRowModel>
        {
            new("team:members", "People & Team",
                Custom: new SettingsCustomField(_ => Table(
                    "People & Team",
                    ["Member", "Role", "Status"],
                    memberRows,
                    sourceNeuronUri: "neuron://local/identity/directory"))),
        };
        if (rosterActions.Length > 0)
        {
            membersSectionRows.Add(new SettingsRowModel("team:manage-friends", "Manage friends",
                Below: _ => OverflowSafeActionRow(rosterActions, maxVisible: 3, automationName: "Manage friends")));
        }

        var teamSummary = new SettingsCustomField(_ => Grid(2, Space.Sm)[
            MetricTile("team-members-kpi", "settings", "Workspace Members", $"{memberRows.Length}", delta: $"{roster.Length} connected friend(s)", deltaTone: "done", statusLabel: "Encrypted", statusTone: "done"),
            MetricTile("team-grants-kpi", "settings", "Active Friend Grants", $"{(state.FriendConnectionGrants ?? []).Length}", delta: "Explicitly scoped", deltaTone: "neutral", statusLabel: "Least privilege", statusTone: "accent")
        ].ToNode());

        var groups = new List<SettingsGroupModel>
        {
            new("friend-codes", "Invite codes & @handle lookup", codeRows,
                Description: "Create or enter a 24-hour invite code to connect another device."),
            new("roster", "Members", membersSectionRows,
                Trailing: _ => StatusPill(StatusKind.Done, $"{memberRows.Length} member(s)")),
            new("access-model", "Ino and apps act as the person who asked",
            [
                new SettingsRowModel("team:access-note", "Scoped access",
                    "Nobody gets more access than their connection allows. Friends only reach explicitly offered rooms, posts, and Shared apps."),
            ]),
        };

        var leading = new List<SettingsCustomField> { teamSummary };
        if (!string.IsNullOrWhiteSpace(state.TeamError))
        {
            leading.Insert(0, new SettingsCustomField(ctx => ErrorBoundaryCard("People & Team error", ctx.App.Workspace.TeamError ?? "", automationName: "People & Team error")));
        }

        return new SettingsPageModel(
            "team",
            "People & Team",
            "Manage friends, 24-hour invite codes, @handle lookup, roles, and connection permissions.",
            groups,
            Leading: leading);
    }

    private static SettingsPageModel PersonPage(WorkspacePrivacySettingsState state, string subPage)
    {
        var roster = state.TeamRoster ?? [];
        var grants = state.FriendConnectionGrants ?? [];
        var isOwner = string.Equals(subPage, "owner", StringComparison.OrdinalIgnoreCase);
        var matchedFriend = roster.FirstOrDefault(f => string.Equals(f.Account.Value, subPage, StringComparison.OrdinalIgnoreCase));
        var displayLabel = isOwner
            ? state.DisplayName
            : matchedFriend is not null && !string.IsNullOrWhiteSpace(matchedFriend.Name)
                ? $"{matchedFriend.Name} (@{matchedFriend.Account.Value})"
                : subPage;
        var canReadFiles = grants.Contains($"{subPage}:files.read", StringComparer.OrdinalIgnoreCase);
        var canUseRooms = grants.Contains($"{subPage}:rooms.edit", StringComparer.OrdinalIgnoreCase);

        var groups = new List<SettingsGroupModel>
        {
            new("person-details", "Person",
            [
                new SettingsRowModel("person:role", "Role",
                    isOwner ? "You own this workspace." : "A friend with access to what they offer.",
                    Control: _ => Text(isOwner ? "Owner" : "Friend").Muted()),
                new SettingsRowModel("person:write-policy", "Changes",
                    isOwner ? "You can confirm changes in the session." : "Only the resources they offer are reachable."),
            ]),
        };

        if (!isOwner)
        {
            groups.Add(new SettingsGroupModel("person-permissions", "Permissions",
            [
                new SettingsRowModel($"team:perms:{subPage}", "Friend access",
                    Below: _ => OverflowSafeActionRow(
                    [
                        SoftButton(canReadFiles ? "Revoke Files Read" : "Allow Files Read", "folder")
                            .Key($"team:perm-files:{subPage}")
                            .Small()
                            .Sends(new SettingsSetFriendPermission(subPage, "files.read", !canReadFiles))
                            .ToNode(),
                        SoftButton(canUseRooms ? "Revoke Room Apps Edit" : "Allow Room Apps Edit", "check-square")
                            .Key($"team:perm-rooms:{subPage}")
                            .Small()
                            .Sends(new SettingsSetFriendPermission(subPage, "rooms.edit", !canUseRooms))
                            .ToNode(),
                        DangerButton("Unfriend", Icons.Trash2)
                            .Key($"team:unfriend:{subPage}")
                            .Small()
                            .Sends(new SettingsUnfriend(subPage))
                            .ToNode(),
                    ], maxVisible: 3, automationName: "Friend permission actions")),
            ]));
        }

        return new SettingsPageModel(
            $"team-{subPage}",
            displayLabel,
            "Connection permissions and member controls.",
            groups,
            BackLabel: "People & Team",
            Back: _ => Sends(new SettingsGoBack()));
    }

    private static SettingsPageModel NotificationsPage(SettingsContext context)
    {
        var state = context.App.Workspace;
        var pending = state.PendingApprovals ?? [];

        var groups = new List<SettingsGroupModel>
        {
            new("preferences", "Notify me about",
            [
                new SettingsRowModel("notify:approvals", "Pending approvals",
                    "Approvals and confirmations that are waiting for you.",
                    Control: ctx => SettingsControls.InlineToggle(ctx.Children, state.Variables, "notify-approvals", "Notify me about approvals", state.NotifyApprovals)),
                new SettingsRowModel("notify:jobs", "Background jobs",
                    "Jobs and long-running agent work that finish while you are elsewhere.",
                    Control: ctx => SettingsControls.InlineToggle(ctx.Children, state.Variables, "notify-jobs", "Notify me about background jobs", state.NotifyBackgroundJobs)),
                new SettingsRowModel("notify:connections", "Connection health",
                    "Expired sign-ins and connections that stop working.",
                    Control: ctx => SettingsControls.InlineToggle(ctx.Children, state.Variables, "notify-connections", "Notify me about connection health", state.NotifyConnectionHealth)),
                new SettingsRowModel("notify:quiet", "Quiet hours",
                    "No sounds or emails between 22:00 and 07:00. Approvals still wait under the bell.",
                    Control: ctx => SettingsControls.InlineToggle(ctx.Children, state.Variables, "quiet-hours", "Quiet hours", state.QuietHoursEnabled)),
            ]),
        };

        if (pending.Count > 0)
        {
            groups.Add(new SettingsGroupModel("approvals", "Waiting for you",
            [
                .. pending.Select(static approval => new SettingsRowModel(
                    $"settings-approval-{approval.PlanId}",
                    approval.Title,
                    Custom: new SettingsCustomField(_ => ApprovalCard(approval)))),
            ]));
        }

        var notifySummary = new SettingsCustomField(_ => Grid(2, Space.Sm)[
            MetricTile("notify-pending-kpi", "settings", "Pending Approvals", $"{pending.Count}", delta: "Person-only gates", deltaTone: pending.Count > 0 ? "accent" : "done", statusLabel: pending.Count > 0 ? "Needs you" : "Clear", statusTone: pending.Count > 0 ? "accent" : "done"),
            MetricTile("notify-quiet-kpi", "settings", "Quiet Hours", state.QuietHoursEnabled ? "22:00 – 07:00" : "Off", delta: "Approvals still wait under bell", deltaTone: "neutral", statusLabel: state.QuietHoursEnabled ? "Active" : "Standard", statusTone: state.QuietHoursEnabled ? "done" : "neutral")
        ]);

        return new SettingsPageModel(
            "notifications",
            "Notifications",
            "What IntoChat tells you about, and when.",
            groups,
            Leading: [notifySummary]);
    }

    private static Node ApprovalCard(IntoChat.OS.Modules.Apps.Approvals.Approval approval)
    {
        var visual = VisualCatalog.ForApproval(approval.Subject);
        return new ApprovalCardNode(
            $"settings-approval-{approval.PlanId}",
            approval.PlanId,
            approval.Title,
            approval.Detail,
            [new ApprovalRowNode("Subject", "", approval.Subject)],
            SystemName: "Ino",
            Status: "pending",
            Icon: visual.IconKey,
            CapabilityLabel: visual.Label);
    }

    private static SettingsPageModel KeyboardPage() =>
        new(
            "keyboard",
            "Keyboard",
            "Global Console, Companion Mascot, and in-app shortcuts.",
            [
                new SettingsGroupModel("shortcuts", "Keyboard shortcuts",
                [
                    new SettingsRowModel("keyboard:global-console", "Global IntoChat Console",
                        "Anywhere on screen · Summon the floating console and Companion Mascot.",
                        Control: _ => HStack(Space.Xs)[KeyCap("Ctrl+/"), KeyCap("⌘/")]),
                    new SettingsRowModel("keyboard:in-app-console", "In-App Console",
                        "IntoChat · Open the command bar inside the active window.",
                        Control: _ => HStack(Space.Xs)[KeyCap("Ctrl+K"), KeyCap("⌘K")]),
                    new SettingsRowModel("keyboard:new-chat", "New Chat Session",
                        "IntoChat · Start a fresh conversation.",
                        Control: _ => HStack(Space.Xs)[KeyCap("Ctrl+N"), KeyCap("⌘N")]),
                    new SettingsRowModel("keyboard:new-window", "New Window",
                        "IntoChat · Open a new desktop window.",
                        Control: _ => HStack(Space.Xs)[KeyCap("Ctrl+Shift+N"), KeyCap("⌘⇧N")]),
                    new SettingsRowModel("keyboard:settings", "Settings",
                        "IntoChat · Open preferences.",
                        Control: _ => HStack(Space.Xs)[KeyCap("Ctrl+,"), KeyCap("⌘,")]),
                    new SettingsRowModel("keyboard:dismiss", "Dismiss overlay or clear search",
                        "IntoChat · Close open popovers, sheets, or active search.",
                        Control: _ => KeyCap("Esc")),
                    new SettingsRowModel("keyboard:table", "Shortcut reference",
                        Custom: new SettingsCustomField(_ => Table(
                            "Shortcut reference",
                            ["Scope", "Action", "Shortcut"],
                            [
                                ["Anywhere", "Global IntoChat Console", "Ctrl+/ · ⌘/"],
                                ["IntoChat", "In-App Console", "Ctrl+K / ⌘K"],
                                ["IntoChat", "New Chat Session", "Ctrl+N / ⌘N"],
                                ["IntoChat", "New Window", "Ctrl+Shift+N / ⌘⇧N"],
                                ["IntoChat", "Settings", "Ctrl+, / ⌘,"],
                                ["IntoChat", "Dismiss overlay or clear search", "Esc"],
                            ]))),
                ]),
            ]);
}
