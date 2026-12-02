using DigitalBrain.UI;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Friends;

internal static class FriendsViewRenderer
{
    public static Node Render(FriendsAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var friends = state.Friends ?? [];
        var incoming = (state.IncomingRequests ?? []).Where(static r => r.Status == FriendRequestStatus.Pending).ToArray();
        var outgoing = state.OutgoingRequests ?? [];

        var headerActions = new List<Node>
        {
            GhostButton("Refresh", "refresh-cw")
                .Small()
                .Key("friends:refresh")
                .Sends(new FriendsRefresh())
                .ToNode(),
        };

        var sections = new List<Node>
        {
            HeaderBar("Friends", "Connect with peers via @handle friend requests or 15-minute single-use Friend Codes.", [.. headerActions]),
        };

        if (!string.IsNullOrWhiteSpace(state.Error))
        {
            sections.Add(Banner("Friends notice", state.Error!, tone: "error", key: "friends:error"));
        }
        else if (!string.IsNullOrWhiteSpace(state.Status))
        {
            sections.Add(Banner("Friends", state.Status!, tone: "done", key: "friends:status"));
        }

        if (!string.IsNullOrWhiteSpace(state.ActiveDmUri) && !string.IsNullOrWhiteSpace(state.ActiveDmTitle))
        {
            sections.Add(Banner(
                $"DM with {state.ActiveDmTitle}",
                "End-to-end encrypted direct conversation ready.",
                tone: "info",
                action: PrimaryButton("Open DM in Chat", "message-square")
                    .Small()
                    .Key("friends:open-active-dm")
                    .WithIntent(IntentKind.OpenWindow, state.ActiveDmUri!)
                    .ToButton(),
                key: "friends:active-dm-banner"));
        }

        if (!string.IsNullOrWhiteSpace(state.ShareTargetAccount))
        {
            sections.Add(RenderShareExperienceSheet(state, friends));
        }

        sections.Add(HStack(Space.Xs)[
            TabPill("friends", $"Friends ({friends.Length})", state.Tab),
            TabPill("requests", $"Requests ({incoming.Length})", state.Tab),
            TabPill("codes", "15-min Friend Codes", state.Tab)
        ]);

        sections.Add(RenderAddFriendSection(state));

        if (state.Tab is "friends" or "requests")
        {
            sections.Add(RenderRequestsSection(incoming, outgoing));
        }

        if (state.Tab == "friends")
        {
            sections.Add(RenderFriendsSection(state, friends));
        }
        else if (state.Tab == "codes")
        {
            sections.Add(RenderFriendCodesSection(state));
        }

        return VStack(Space.Md, [.. sections]);
    }

    private static Node RenderAddFriendSection(FriendsAppState state)
    {
        var rows = new List<Node>
        {
            SettingRow(
                "friends:handle-search",
                "Find by @handle",
                "Look up a user's public @handle or send a friend request directly.",
                below: VStack(Space.Sm)[
                    HStack(Space.Xs)[
                        SearchField("@handle (e.g. alice)", "Handle")
                            .Key("friends:handle-input")
                            .NoLabel()
                            .Value(state.HandleQuery)
                            .SendsOnChange(Sends(new FriendsEditHandle())),
                        Button("Lookup", "search")
                            .Small()
                            .Key("friends:lookup-btn")
                            .Sends(new FriendsLookupHandle())
                            .ToButton(),
                        PrimaryButton("Add Friend", "user-plus")
                            .Small()
                            .Key("friends:send-request-btn")
                            .Sends(new FriendsSendRequest())
                            .ToButton()
                    ],
                    TextField("Optional note", "Hi! Let's connect on IntoChat.")
                        .Key("friends:note-input")
                        .Value(state.RequestNote)
                        .SendsOnChange(Sends(new FriendsEditNote()))
                ]),
        };

        if (state.LookupResult is { } lookup)
        {
            if (lookup.Found)
            {
                var statusLabel = lookup.AlreadyFriend ? "Already friends"
                    : lookup.HasPendingRequest ? "Request pending"
                    : $"Brain {lookup.Brain?.Value}";
                rows.Add(SettingRow(
                    "friends:lookup-result",
                    $"@{lookup.Handle}",
                    $"{lookup.DisplayName ?? lookup.Handle} · {statusLabel}",
                    control: lookup.AlreadyFriend || lookup.HasPendingRequest
                        ? StatusPill(StatusKind.Done, statusLabel)
                        : PrimaryButton("Send Request", "send")
                            .Small()
                            .Key($"friends:send-looked-up:{lookup.Handle}")
                            .Sends(new FriendsSendRequest(lookup.Handle))
                            .ToButton()));
            }
            else
            {
                rows.Add(SettingRow("friends:lookup-missing", $"@{lookup.Handle}", "No brain found for that @handle.",
                    control: StatusPill(StatusKind.Idle, "Not found")));
            }
        }

        return SettingsSection("add-friend", "Add Friend by @handle", rows);
    }

    private static Node RenderRequestsSection(FriendRequest[] incoming, FriendRequest[] outgoing)
    {
        var rows = new List<Node>();
        if (incoming.Length == 0 && outgoing.Length == 0)
        {
            rows.Add(MutedText("No pending friend requests.").ToNode());
        }
        else
        {
            foreach (var req in incoming)
            {
                var sub = string.IsNullOrWhiteSpace(req.Note)
                    ? $"@{req.FromHandle} ({req.FromBrain.Value})"
                    : $"@{req.FromHandle} · \"{req.Note}\"";
                rows.Add(SettingRow(
                    $"friends:req-in:{req.RequestId}",
                    $"{req.FromName} wants to connect",
                    sub,
                    control: HStack(Space.Xs)[
                        PrimaryButton("Accept", "check")
                            .Small()
                            .Key($"friends:accept:{req.RequestId}")
                            .Sends(new FriendsAcceptRequest(req.RequestId))
                            .ToButton(),
                        GhostButton("Decline", "x")
                            .Small()
                            .Key($"friends:decline:{req.RequestId}")
                            .Sends(new FriendsDeclineRequest(req.RequestId))
                            .ToButton()
                    ]));
            }

            foreach (var req in outgoing)
            {
                var kind = req.Status switch
                {
                    FriendRequestStatus.Accepted => StatusKind.Done,
                    FriendRequestStatus.Declined => StatusKind.Error,
                    _ => StatusKind.NeedsYou,
                };
                rows.Add(SettingRow(
                    $"friends:req-out:{req.RequestId}",
                    $"Sent to @{req.ToHandle}",
                    string.IsNullOrWhiteSpace(req.Note) ? req.ToBrain.Value : req.Note,
                    control: StatusPill(kind, req.Status.ToString())));
            }
        }

        return SettingsSection("requests", "Friend Requests", rows,
            trailing: Text($"{incoming.Length} incoming").Muted().Tabular().ToNode());
    }

    private static Node RenderFriendsSection(FriendsAppState state, Friend[] friends)
    {
        var rows = new List<Node>();
        if (friends.Length == 0)
        {
            rows.Add(Empty(
                "No connected friends yet",
                "Search for a peer by @handle above or exchange a 15-minute single-use Friend Code."));
        }
        else
        {
            var dmMap = state.FriendDmIds ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var friend in friends.OrderBy(static f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                var hasExistingDm = dmMap.TryGetValue(friend.Account.Value, out var dmId) && !string.IsNullOrWhiteSpace(dmId);
                ButtonBuilder dmButton = Button("Open DM", "message-square")
                    .Small()
                    .Key($"friends:open-dm:{friend.Account.Value}");

                Node dmAction = hasExistingDm
                    ? dmButton.WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("ino", new InoNavArgs(ConversationId: dmId)).Arg).ToButton()
                    : dmButton.Sends(new FriendsOpenDm(friend.Account.Value)).ToButton();

                rows.Add(SettingRow(
                    $"friends:row:{friend.Account.Value}",
                    friend.Name,
                    $"@{friend.Account.Value} · {friend.Brain.Value}",
                    control: HStack(Space.Xs)[
                        dmAction,
                        PrimaryButton("Share Experience", "sparkles")
                            .Small()
                            .Key($"friends:share:{friend.Account.Value}")
                            .Sends(new FriendsBeginShareExperience(friend.Account.Value))
                            .ToButton(),
                        GhostButton("Unfriend")
                            .Small()
                            .Key($"friends:unfriend:{friend.Account.Value}")
                            .Sends(new FriendsUnfriend(friend.Account.Value))
                            .ToButton()
                    ]));
            }
        }

        return SettingsSection("connected", "Connected Friends", rows,
            trailing: Text($"{friends.Length}").Muted().Tabular().ToNode());
    }

    private static Node RenderFriendCodesSection(FriendsAppState state)
    {
        var rows = new List<Node>
        {
            SettingRow(
                "friends:mint-code",
                "Generate 15-minute Friend Code",
                "Single-use encrypted handshake code valid for 15 minutes.",
                control: PrimaryButton("Generate 15-min Code", "key-round")
                    .Small()
                    .Key("friends:mint-code-btn")
                    .Sends(new FriendsMintCode())
                    .ToButton(),
                below: string.IsNullOrWhiteSpace(state.GeneratedCode)
                    ? null
                    : HStack(Space.Xs)[
                        StatusPill(StatusKind.Done, state.GeneratedCode!),
                        Button("Copy", "copy")
                            .Small()
                            .Key("friends:copy-code")
                            .WithIntent(IntentKind.Copy, state.GeneratedCode!)
                            .ToButton()
                    ].ToNode()),
            SettingRow(
                "friends:redeem-code",
                "Redeem Friend Code",
                "Paste a friend's 12-character code (e.g. ABCD-EFGH-JKMN).",
                below: HStack(Space.Xs)[
                    TextField("Friend code", "ABCD-EFGH-JKMN")
                        .Key("friends:redeem-input")
                        .NoLabel()
                        .Value(state.RedeemCodeInput)
                        .SendsOnChange(Sends(new FriendsEditRedeemCode())),
                    PrimaryButton("Redeem", "check-circle")
                        .Small()
                        .Key("friends:redeem-btn")
                        .Sends(new FriendsRedeemCode())
                        .ToButton()
                ]),
        };

        return SettingsSection("codes", "15-Minute Friend Codes", rows);
    }

    private static Node RenderShareExperienceSheet(FriendsAppState state, Friend[] friends)
    {
        var targetAccount = state.ShareTargetAccount!;
        var targetName = friends.FirstOrDefault(f => string.Equals(f.Account.Value, targetAccount, StringComparison.OrdinalIgnoreCase))?.Name
            ?? targetAccount;
        var experiences = state.ShareableExperiences ?? [];

        var body = new List<Node>();
        if (experiences.Length == 0)
        {
            body.Add(MutedText("No Experiences published in Marketplace yet.").ToNode());
        }
        else
        {
            foreach (var exp in experiences)
            {
                body.Add(SettingRow(
                    $"friends:share-exp:{exp.ExperienceId}",
                    exp.Title,
                    $"{exp.ExperienceId} · v{exp.Version} · {exp.ScriptCount} script(s)",
                    control: PrimaryButton("Send to DM", "send")
                        .Small()
                        .Key($"friends:confirm-share:{exp.ExperienceId}")
                        .Sends(new FriendsShareExperience(targetAccount, exp.ExperienceId))
                        .ToButton()));
            }
        }

        body.Add(GhostButton("Cancel")
            .Small()
            .Key("friends:cancel-share")
            .Sends(new FriendsCancelShare())
            .ToButton());

        return Card($"Share Experience with {targetName}", "Embeds a cross-brain-safe Experience card directly into your E2EE DM.", [.. body]);
    }

    private static Node TabPill(string id, string label, string active)
        => (string.Equals(id, active, StringComparison.OrdinalIgnoreCase) ? PrimaryButton(label) : Button(label))
            .Small()
            .Key($"friends:tab:{id}")
            .Style(OsMixStyles.FilterPill(string.Equals(id, active, StringComparison.OrdinalIgnoreCase)))
            .Sends(new FriendsSetTab(id))
            .ToNode();
}
