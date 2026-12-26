using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.UI;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;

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
            new(_ => Grid(
                2,
                Space.Sm,
                new MetricTileNode("team-members-kpi", "settings", "Workspace Members", $"{memberCount}", Delta: $"{friendCount} connected friend(s)", DeltaTone: "done", StatusLabel: "Encrypted", StatusTone: "done"),
                new MetricTileNode("team-grants-kpi", "settings", "Active Friend Grants", $"{(state.FriendConnectionGrants ?? []).Length}", Delta: "Explicitly scoped", DeltaTone: "neutral", StatusLabel: "Least privilege", StatusTone: "accent"))),
        };
        if (!string.IsNullOrWhiteSpace(state.TeamError))
        {
            list.Insert(0, new(ctx => new ErrorBoundaryNode("People & Team error", ctx.App.Workspace.TeamError ?? "", AutomationName: "People & Team error")));
        }

        return list;
    }

    private static List<SettingsRowModel> BuildInviteCodeRows(WorkspacePrivacySettingsState state)
    {
        var rows = new List<SettingsRowModel>
        {
            new("team:actions", "Invitations & codes") { Below = _ => new ActionRowNode([
                Kit.Button("Create 24-hour invite code", new SettingsMintFriendCode(), ButtonVariant.Primary, "key-round", "team:mint-code", small: true),
                Kit.Button("Invite teammate", new SettingsNavigate("team", "", "invite"), ButtonVariant.Soft, "user-plus", "team:invite", small: true),
                Kit.Button("Inspect owner grants", new SettingsNavigate("team", "owner"), ButtonVariant.Soft, "shield-check", "team:owner-grants", small: true),
            ], MaxVisible: 3, AutomationName: "Team invitation actions") },
            new("team:handle-lookup", "Look up @handle") { Below = _ => SettingsControls.FriendHandleForm() },
            new("team:redeem-code", "Enter invite code") { Below = _ => SettingsControls.FriendRedeemForm() },
        };
        if (!string.IsNullOrWhiteSpace(state.ActiveFriendCode))
        {
            rows.Add(new("team:friend-code", "Active 24-hour invite code", Custom: new(ctx => new InfoBar("Active 24-hour invite code", ctx.App.Workspace.ActiveFriendCode ?? "", "done"))));
        }
        if (!string.IsNullOrWhiteSpace(state.HandleLookupResult))
        {
            rows.Add(new("team:lookup-result", "Lookup", $"Lookup: {state.HandleLookupResult}"));
        }

        return rows;
    }

    private static List<SettingsRowModel> BuildMembersRows(IntoChat.Sdk.Identity.Friends.Friend[] roster, IReadOnlyList<string>[] memberRows)
    {
        var rows = new List<SettingsRowModel>
        {
            new("team:members", "People & Team", Custom: new(_ => new DataTable("People & Team", ["Member", "Role", "Status"], memberRows, "neuron://local/identity/directory"))),
        };
        if (roster.Length > 0)
        {
            var actions = roster.Select(static f => (Node)Kit.Button(string.IsNullOrWhiteSpace(f.Name) ? $"Manage @{f.Account.Value}" : $"Manage {f.Name}",
                new SettingsNavigate("team", f.Account.Value), ButtonVariant.Soft, "user", $"team:person:{f.Account.Value}", small: true)).ToArray();
            rows.Add(new("team:manage-friends", "Manage friends") { Below = _ => new ActionRowNode(actions, MaxVisible: 3, AutomationName: "Manage friends") });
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
                new("person:role", "Role", isOwner ? "You own this workspace." : "A friend with access to what they offer.", Control: _ => new Text(isOwner ? "Owner" : "Friend") { Tone = "muted" }),
                new("person:write-policy", "Changes", isOwner ? "You can confirm changes in the session." : "Only the resources they offer are reachable."),
            ]),
        };
        if (!isOwner)
        {
            groups.Add(new("person-permissions", "Permissions", [
                new($"team:perms:{subPage}", "Friend access")
                {
                    Below = _ => new ActionRowNode([
                        Kit.Button(canReadFiles ? "Revoke Files Read" : "Allow Files Read", new SettingsSetFriendPermission(subPage, "files.read", !canReadFiles), ButtonVariant.Soft, "folder", $"team:perm-files:{subPage}", small: true),
                        Kit.Button(canUseRooms ? "Revoke Room Apps Edit" : "Allow Room Apps Edit", new SettingsSetFriendPermission(subPage, "rooms.edit", !canUseRooms), ButtonVariant.Soft, "check-square", $"team:perm-rooms:{subPage}", small: true),
                        Kit.Button("Unfriend", new SettingsUnfriend(subPage), ButtonVariant.DangerSecondary, Icons.Trash2, $"team:unfriend:{subPage}", small: true),
                    ], MaxVisible: 3, AutomationName: "Friend permission actions"),
                },
            ]));
        }

        return new SettingsPageModel($"team-{subPage}", displayLabel, "Connection permissions and member controls.", groups, BackLabel: "People & Team", Back: _ => Sends(new SettingsGoBack()));
    }
}
