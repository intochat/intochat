using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

internal sealed class WorkspaceSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["team", "notifications", "keyboard"];

    public Node Render(string pageId, SettingsContext context) => pageId switch
    {
        "team" => SettingsPageRenderer.Render(TeamPage(context), context),
        "notifications" => SettingsPageRenderer.Render(NotificationsKeyboardPages.NotificationsPage(context), context),
        _ => SettingsPageRenderer.Render(NotificationsKeyboardPages.KeyboardPage(), context),
    };

    private static SettingsPageModel TeamPage(SettingsContext context)
    {
        var state = context.App.Workspace;
        if (!string.IsNullOrWhiteSpace(context.App.SubPage)) { return PersonPage(state, context.App.SubPage); }

        var roster = state.TeamRoster ?? [];
        IReadOnlyList<string>[] memberRows =
        [
            [state.DisplayName, "Owner", "Active"],
            .. roster.Select(static f => (IReadOnlyList<string>)[string.IsNullOrWhiteSpace(f.Name) ? $"@{f.Account.Value}" : $"{f.Name} (@{f.Account.Value})", "Friend", "Verified"]),
        ];
        var membersRows = BuildMembersRows(roster, memberRows);
        var leading = BuildTeamLeading(state, memberRows.Length, roster.Length);
        var groups = new List<SettingsGroupModel>
        {
            new("friend-codes", "Invite codes & @handle lookup", BuildInviteCodeRows(state), Description: "Create or enter a 24-hour invite code to connect another device."),
            new("roster", "Members", membersRows, Trailing: _ => StatusPill(StatusKind.Done, $"{memberRows.Length} member(s)")),
            new("access-model", "Ino and apps act as the person who asked", [new("team:access-note", "Scoped access", "Nobody gets more access than their connection allows. Friends only reach explicitly offered rooms, posts, and Shared apps.")]),
        };

        return new SettingsPageModel("team", "People & Team", "Manage friends, 24-hour invite codes, @handle lookup, roles, and connection permissions.", groups, Leading: leading);
    }

    private static List<SettingsCustomField> BuildTeamLeading(WorkspacePrivacySettingsState state, int memberCount, int friendCount)
    {
        var list = new List<SettingsCustomField>
        {
            new(_ => Grid(2, Space.Sm)[
                MetricTile("team-members-kpi", "settings", "Workspace Members", $"{memberCount}", delta: $"{friendCount} connected friend(s)", deltaTone: "done", statusLabel: "Encrypted", statusTone: "done"),
                MetricTile("team-grants-kpi", "settings", "Active Friend Grants", $"{(state.FriendConnectionGrants ?? []).Length}", delta: "Explicitly scoped", deltaTone: "neutral", statusLabel: "Least privilege", statusTone: "accent"),
            ].ToNode()),
        };
        if (!string.IsNullOrWhiteSpace(state.TeamError))
        {
            list.Insert(0, new(ctx => ErrorBoundaryCard("People & Team error", ctx.App.Workspace.TeamError ?? "", automationName: "People & Team error")));
        }

        return list;
    }

    private static List<SettingsRowModel> BuildInviteCodeRows(WorkspacePrivacySettingsState state)
    {
        var rows = new List<SettingsRowModel>
        {
            new("team:actions", "Invitations & codes", Below: _ => OverflowSafeActionRow([
                PrimaryButton("Create 24-hour invite code", "key-round").Key("team:mint-code").Small().Sends(new SettingsMintFriendCode()).ToNode(),
                SoftButton("Invite teammate", "user-plus").Key("team:invite").Small().Sends(new SettingsNavigate("team", "", "invite")).ToNode(),
                SoftButton("Inspect owner grants", "shield-check").Key("team:owner-grants").Small().Sends(new SettingsNavigate("team", "owner")).ToNode(),
            ], maxVisible: 3, automationName: "Team invitation actions")),
            new("team:handle-lookup", "Look up @handle", Below: _ => SettingsControls.FriendHandleForm()),
            new("team:redeem-code", "Enter invite code", Below: _ => SettingsControls.FriendRedeemForm()),
        };
        if (!string.IsNullOrWhiteSpace(state.ActiveFriendCode))
        {
            rows.Add(new("team:friend-code", "Active 24-hour invite code", Custom: new(ctx => Banner("Active 24-hour invite code", ctx.App.Workspace.ActiveFriendCode ?? "", tone: "done"))));
        }
        if (!string.IsNullOrWhiteSpace(state.HandleLookupResult))
        {
            rows.Add(new("team:lookup-result", "Lookup", $"Lookup: {state.HandleLookupResult}"));
        }

        return rows;
    }

    private static List<SettingsRowModel> BuildMembersRows(Modules.Identity.Contracts.Handles.Friend[] roster, IReadOnlyList<string>[] memberRows)
    {
        var rows = new List<SettingsRowModel>
        {
            new("team:members", "People & Team", Custom: new(_ => Table("People & Team", ["Member", "Role", "Status"], memberRows, sourceNeuronUri: "neuron://local/identity/directory"))),
        };
        if (roster.Length > 0)
        {
            var actions = roster.Select(static f => SoftButton(string.IsNullOrWhiteSpace(f.Name) ? $"Manage @{f.Account.Value}" : $"Manage {f.Name}", "user")
                .Key($"team:person:{f.Account.Value}").Small().Sends(new SettingsNavigate("team", f.Account.Value)).ToNode()).ToArray();
            rows.Add(new("team:manage-friends", "Manage friends", Below: _ => OverflowSafeActionRow(actions, maxVisible: 3, automationName: "Manage friends")));
        }

        return rows;
    }

    private static SettingsPageModel PersonPage(WorkspacePrivacySettingsState state, string subPage)
    {
        var roster = state.TeamRoster ?? [];
        var grants = state.FriendConnectionGrants ?? [];
        var isOwner = string.Equals(subPage, "owner", StringComparison.OrdinalIgnoreCase);
        var matched = roster.FirstOrDefault(f => string.Equals(f.Account.Value, subPage, StringComparison.OrdinalIgnoreCase));
        var displayLabel = isOwner ? state.DisplayName : matched is not null && !string.IsNullOrWhiteSpace(matched.Name) ? $"{matched.Name} (@{matched.Account.Value})" : subPage;
        var canReadFiles = grants.Contains($"{subPage}:files.read", StringComparer.OrdinalIgnoreCase);
        var canUseRooms = grants.Contains($"{subPage}:rooms.edit", StringComparer.OrdinalIgnoreCase);

        var groups = new List<SettingsGroupModel>
        {
            new("person-details", "Person", [
                new("person:role", "Role", isOwner ? "You own this workspace." : "A friend with access to what they offer.", Control: _ => Text(isOwner ? "Owner" : "Friend").Muted()),
                new("person:write-policy", "Changes", isOwner ? "You can confirm changes in the session." : "Only the resources they offer are reachable."),
            ]),
        };
        if (!isOwner)
        {
            groups.Add(new("person-permissions", "Permissions", [
                new($"team:perms:{subPage}", "Friend access", Below: _ => OverflowSafeActionRow([
                    SoftButton(canReadFiles ? "Revoke Files Read" : "Allow Files Read", "folder").Key($"team:perm-files:{subPage}").Small().Sends(new SettingsSetFriendPermission(subPage, "files.read", !canReadFiles)).ToNode(),
                    SoftButton(canUseRooms ? "Revoke Room Apps Edit" : "Allow Room Apps Edit", "check-square").Key($"team:perm-rooms:{subPage}").Small().Sends(new SettingsSetFriendPermission(subPage, "rooms.edit", !canUseRooms)).ToNode(),
                    DangerButton("Unfriend", Icons.Trash2).Key($"team:unfriend:{subPage}").Small().Sends(new SettingsUnfriend(subPage)).ToNode(),
                ], maxVisible: 3, automationName: "Friend permission actions")),
            ]));
        }

        return new SettingsPageModel($"team-{subPage}", displayLabel, "Connection permissions and member controls.", groups, BackLabel: "People & Team", Back: _ => Sends(new SettingsGoBack()));
    }
}
