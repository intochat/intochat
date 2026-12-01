using DigitalBrain.UI;
using IntoChat.OS.Host.Visuals;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

/// <summary>
/// Bounded section renderer for Apps, Variables &amp; Secrets, Billing, Team &amp; Permissions,
/// Notifications &amp; Approvals, Keyboard shortcuts, and Danger Zone.
/// </summary>
internal static class SettingsWorkspaceAndSystemView
{
    public static Node RenderVariablesSection(WorkspacePrivacySettingsState state)
    {
        IReadOnlyList<string>[] rows =
        [
            ["DEFAULT_MODEL", state.DefaultModel, "brain"],
            ["STYLE_PRESET", state.StylePreset, "local"],
            ["TIME_ZONE", state.TimeZone, "local"],
            .. (state.Variables ?? []).Select(static variable => (IReadOnlyList<string>)
            [
                variable.Key,
                SettingsRules.RedactSecretDisplay(variable.Key, variable.Value),
                "brain",
            ]),
        ];

        return SettingsPage(
            "variables",
            "Variables and secrets",
            [
                SettingsSection("entries", "Scoped entries",
                [
                    Table("Variables & secrets", ["Key", "Value", "Scope"], rows, sourceNeuronUri: "neuron://local/os.settings/settings"),
                ], trailing: StatusPill(StatusKind.Done, $"{rows.Length} scoped entries")),
            ],
            line: "Key-value configuration scoped across local, brain, and system — secret values are always redacted.");
    }

    public static Node RenderBillingSection(ModelsBillingSettingsState state) =>
        SettingsPage(
            "billing",
            "Billing & Usage",
            [
                SettingsSection("summary", "Usage summary",
                [
                    SettingRow("bill-credits", "Metered spend", state.ComputeRowsSummary, control: Text(state.ComputeSpendUsd).Tabular()),
                    SettingRow("bill-tokens", "Default model", "Active routing", control: Text(state.DefaultModel).Muted()),
                    SettingRow("bill-limit", "Monthly cap", state.ComputeBudgetExceeded ? "Cap exceeded" : "Within cap", control: Text(state.ComputeBudgetUsd).Tabular()),
                ], trailing: StatusPill(
                    state.ComputeBudgetExceeded ? StatusKind.Error : StatusKind.Done,
                    state.ComputeBudgetExceeded ? "Monthly cap exceeded" : "Within monthly cap")),
                SettingsSection("caps", "Monthly spend cap",
                [
                    SettingRow("billing:caps", "Guardrail limit", "Rule-guarded monthly spend caps.",
                        below: HStack(Space.Sm)[
                            (state.MonthlyBudgetMicros == 10_000_000L ? PrimaryButton("Set $10 cap", "gauge") : Button("Set $10 cap", "gauge"))
                                .Key("billing-cap-10")
                                .Small()
                                .Style(OsMixStyles.FilterPill(state.MonthlyBudgetMicros == 10_000_000L))
                                .Guard(SettingsRules.ValidateBudget(10_000_000L))
                                .Sends(new SettingsSetBudget(10_000_000L)),
                            (state.MonthlyBudgetMicros == 50_000_000L ? PrimaryButton("Set $50 cap", "gauge") : Button("Set $50 cap", "gauge"))
                                .Key("billing-cap-50")
                                .Small()
                                .Style(OsMixStyles.FilterPill(state.MonthlyBudgetMicros == 50_000_000L))
                                .Guard(SettingsRules.ValidateBudget(50_000_000L))
                                .Sends(new SettingsSetBudget(50_000_000L)),
                            (state.MonthlyBudgetMicros == 200_000_000L ? PrimaryButton("Set $200 cap", "gauge") : Button("Set $200 cap", "gauge"))
                                .Key("billing-cap-200")
                                .Small()
                                .Style(OsMixStyles.FilterPill(state.MonthlyBudgetMicros == 200_000_000L))
                                .Guard(SettingsRules.ValidateBudget(200_000_000L))
                                .Sends(new SettingsSetBudget(200_000_000L)),
                            Button("Usage details", "wallet")
                                .Key("billing-open-usage")
                                .Small()
                                .WithIntent(IntentKind.OpenWindow, UsageDetailsUri)
                        ]),
                ]),
            ],
            line: "Real-time token consumption, credit balance, and Rule-guarded monthly spend caps.");

    // Usage is folded into this section (the launcher hides it); the full 30-day breakdown still opens as app.usage.
    internal const string UsageDetailsUri = "os://window/open?app=usage";

    public static Node RenderTeamSection(WorkspacePrivacySettingsState state, string? subPage, SettingsChildren children)
    {
        var roster = state.TeamRoster ?? [];
        var grants = state.FriendConnectionGrants ?? [];

        if (!string.IsNullOrWhiteSpace(subPage))
        {
            var isOwner = string.Equals(subPage, "owner", StringComparison.OrdinalIgnoreCase);
            var matchedFriend = roster.FirstOrDefault(f => string.Equals(f.Account.Value, subPage, StringComparison.OrdinalIgnoreCase));
            var displayLabel = isOwner
                ? state.DisplayName
                : matchedFriend is not null && !string.IsNullOrWhiteSpace(matchedFriend.Name)
                    ? $"{matchedFriend.Name} (@{matchedFriend.Account.Value})"
                    : subPage;
            var canReadFiles = grants.Contains($"{subPage}:files.read", StringComparer.OrdinalIgnoreCase);
            var canUseRooms = grants.Contains($"{subPage}:rooms.edit", StringComparer.OrdinalIgnoreCase);

            var detailSections = new List<Node>
            {
                SettingsSection("person-details", $"PersonPage · {displayLabel}",
                [
                    Table(displayLabel, ["Property", "Value"],
                    [
                        ["Member", displayLabel],
                        ["Role", isOwner ? "Owner · Full brain administration" : "Friend · Cross-brain E2EE peer"],
                        ["Write policy", isOwner ? "Gate 2.0 ApprovalCard required" : "Scoped to offered resources only"],
                    ]),
                ], description: "Individual role, connection permissions, and friend access"),
            };

            if (!isOwner)
            {
                detailSections.Add(SettingsSection("person-permissions", "Permissions",
                [
                    SettingRow($"team:perms:{subPage}", "Friend access",
                        below: HStack(Space.Sm)[
                            Button(canReadFiles ? "Revoke Files Read" : "Allow Files Read", "folder")
                                .Key($"team:perm-files:{subPage}")
                                .Small()
                                .Sends(new SettingsSetFriendPermission(subPage, "files.read", !canReadFiles))
                                .ToNode(),
                            Button(canUseRooms ? "Revoke Room Apps Edit" : "Allow Room Apps Edit", "check-square")
                                .Key($"team:perm-rooms:{subPage}")
                                .Small()
                                .Sends(new SettingsSetFriendPermission(subPage, "rooms.edit", !canUseRooms))
                                .ToNode(),
                            DangerButton("Unfriend", Icons.Trash2)
                                .Key($"team:unfriend:{subPage}")
                                .Small()
                                .Sends(new SettingsUnfriend(subPage))
                                .ToNode()
                        ]),
                ]));
            }

            return SettingsPage(
                $"team-{subPage}",
                $"People & Team / {displayLabel}",
                [.. detailSections],
                line: "Connection permissions and member controls.",
                backLabel: "Back to People & Team",
                back: Sends(new SettingsGoBack()));
        }

        IReadOnlyList<string>[] memberRows =
        [
            [state.DisplayName, "Owner", "Active"],
            .. roster.Select(static friend =>
            {
                var label = string.IsNullOrWhiteSpace(friend.Name) ? $"@{friend.Account.Value}" : $"{friend.Name} (@{friend.Account.Value})";
                return (IReadOnlyList<string>)[label, "Friend", "Verified"];
            }),
        ];

        var rosterActions = roster.Select(static friend => Button(
                string.IsNullOrWhiteSpace(friend.Name) ? $"Manage @{friend.Account.Value}" : $"Manage {friend.Name}", "user")
            .Key($"team:person:{friend.Account.Value}")
            .Small()
            .Sends(new SettingsNavigate("team", friend.Account.Value))
            .ToNode()).ToArray();

        var codeRows = new List<Node>
        {
            SettingRow("team:actions", "Invitations & codes",
                below: HStack(Space.Sm)[
                    PrimaryButton("Mint 24h friend code", "key-round")
                        .Key("team:mint-code")
                        .Small()
                        .Sends(new SettingsMintFriendCode())
                        .ToNode(),
                    Button("Invite teammate", "user-plus")
                        .Key("team:invite")
                        .Small()
                        .Sends(new SettingsNavigate("team", "", "invite"))
                        .ToNode(),
                    Button("Inspect owner grants", "shield-check")
                        .Key("team:owner-grants")
                        .Small()
                        .Sends(new SettingsNavigate("team", "owner"))
                        .ToNode()
                ]),
            SettingRow("team:handle-lookup", "Look up @handle", below: SettingsControls.FriendHandleForm(children)),
            SettingRow("team:redeem-code", "Redeem friend code", below: SettingsControls.FriendRedeemForm(children)),
        };
        if (!string.IsNullOrWhiteSpace(state.ActiveFriendCode)) { codeRows.Add(Banner("Active 24h friend code", state.ActiveFriendCode, tone: "done")); }
        if (!string.IsNullOrWhiteSpace(state.HandleLookupResult)) { codeRows.Add(SettingRow("team:lookup-result", "Lookup", $"Lookup: {state.HandleLookupResult}")); }

        var membersSectionRows = new List<Node>
        {
            Table("People & Team", ["Member", "Role", "Status"], memberRows, sourceNeuronUri: "neuron://local/identity/directory"),
        };
        if (rosterActions.Length > 0)
        {
            membersSectionRows.Add(SettingRow("team:manage-friends", "Manage friends", below: HStack(Space.Xs, rosterActions)));
        }

        var teamSections = new List<Node>();
        if (!string.IsNullOrWhiteSpace(state.TeamError)) { teamSections.Add(Banner("People & Team", state.TeamError, tone: "error")); }
        teamSections.Add(SettingsSection("friend-codes", "Friend codes & @handle lookup", [.. codeRows],
            description: "Mint or redeem a 24h friend code to establish an E2EE cross-brain peer connection"));
        teamSections.Add(SettingsSection("roster", "Members", [.. membersSectionRows],
            trailing: StatusPill(StatusKind.Done, $"{memberRows.Length} member(s)")));
        teamSections.Add(SettingsSection("access-model", "Ino and apps act as the person who asked",
        [
            SettingRow("team:access-note", "Scoped access", "Nobody gets more access than their connection allows. Friends only reach explicitly offered rooms, posts, and [Shareable] mini-apps."),
        ]));

        return SettingsPage(
            "team",
            "People & Team",
            [.. teamSections],
            line: "Manage friends, 24h friend codes, @handle lookup, roles, and connection permissions.");
    }

    public static Node RenderNotificationsSection(WorkspacePrivacySettingsState state, SettingsChildren children)
    {
        var pending = state.PendingApprovals ?? [];
        var approvalCards = pending.Select(static approval =>
        {
            var visual = VisualCatalog.ForApproval(approval.Subject);
            return (Node)new ApprovalCardNode(
                $"settings-approval-{approval.PlanId}",
                approval.PlanId,
                approval.Title,
                approval.Detail,
                [new ApprovalRowNode("Subject", "", approval.Subject)],
                SystemName: "Ino",
                Status: "pending",
                Icon: visual.IconKey,
                CapabilityLabel: visual.Label);
        }).ToArray();

        var sections = new List<Node>
        {
            SettingsSection("preferences", "Alert preferences",
            [
                SettingRow("notify:approvals", "Pending approvals",
                    below: SettingsControls.ToggleSwitch(children, state.Variables, "notify-approvals", "Needs you · ApprovalCards waiting for confirmation", state.NotifyApprovals)),
                SettingRow("notify:jobs", "Background jobs",
                    below: SettingsControls.ToggleSwitch(children, state.Variables, "notify-jobs", "Background jobs & long-running agent completions", state.NotifyBackgroundJobs)),
                SettingRow("notify:connections", "Connection health",
                    below: SettingsControls.ToggleSwitch(children, state.Variables, "notify-connections", "Connection expirations & health probe failures", state.NotifyConnectionHealth)),
                SettingRow("notify:quiet", "Quiet hours",
                    below: SettingsControls.ToggleSwitch(children, state.Variables, "quiet-hours", "Quiet hours schedule (22:00 – 07:00)", state.QuietHoursEnabled)),
            ], trailing: StatusPill(
                pending.Count > 0 ? StatusKind.NeedsYou : StatusKind.Done,
                pending.Count > 0 ? $"{pending.Count} awaiting approval" : "No pending approvals")),
        };

        if (approvalCards.Length > 0)
        {
            sections.Add(SettingsSection("approvals", "Pending approvals", approvalCards));
        }

        return SettingsPage(
            "notifications",
            "Notifications",
            [.. sections],
            line: "Choose which neural events alert you and review pending approvals.");
    }

    public static Node RenderKeyboardSection() =>
        SettingsPage(
            "keyboard",
            "Keyboard",
            [
                SettingsSection("shortcuts", "Keyboard shortcuts",
                [
                    Table(
                        "Keyboard shortcuts",
                        ["Scope", "Action", "Shortcut"],
                        [
                            ["Desktop", "Open command palette", "Ctrl+K / ⌘K"],
                            ["Desktop", "Switch recent windows", "Alt+` / ⌥`"],
                            ["Settings", "Dismiss modal sheet or clear search", "Esc"],
                        ],
                        sourceNeuronUri: "neuron://local/apps/settings#keyboard"),
                ]),
            ],
            line: "Global hotkeys across Desktop, Conversation, and Editor.");

    // The Danger zone's controlled check box: also cancel Ino's running flows when it is stopped.
    public const string CancelInoFlowsKey = "danger-stop-ino-cancel-flows";

    public static Node RenderDangerSection(GeneralAppearanceState state, Func<string, CheckBoxProps, Node> checkBox)
    {
        var archiveRows = new List<Node>
        {
            SettingRow("danger:archive-actions", "Brain archive & reset", "Export or restore a portable archive, or permanently reset this brain.",
                below: HStack(Space.Sm)[
                    PrimaryButton("Export brain archive", "download")
                        .Key("danger:export-brain")
                        .Small()
                        .Sends(new SettingsExportBrain()),
                    Button("Restore brain archive", "upload")
                        .Key("danger:import-brain")
                        .Small()
                        .Sends(new SettingsImportBrain()),
                    DangerButton("Delete account / reset brain", Icons.Trash2)
                        .Key("danger:reset-brain")
                        .Small()
                        .Sends(new SettingsNavigate("danger", "", "confirm-delete"))
                ]),
        };
        if (!string.IsNullOrWhiteSpace(state.ExportedArchiveJson))
        {
            archiveRows.Add(CodeBlock("Exported brain archive", state.ExportedArchiveJson, "json"));
        }

        return SettingsPage(
            "danger",
            "Danger zone",
            [
                RenderInoStopSection(state, checkBox),
                SettingsSection("archive", "Portable archive & reset", [.. archiveRows]),
            ],
            line: "Stop Ino, portable brain archive export/restore and irreversible account actions.",
            meta: StatusPill(StatusKind.NeedsYou, "Two-step confirmation enforced on destructive actions"),
            danger: true);
    }

    // The cancel-flows choice is mounted in every state of the card (a child that comes and goes is read after it is gone), so
    // it can still be changed in the confirmation, and while stopped it shows, read-only, what the stop did.
    private static Node CancelFlowsCheckBox(GeneralAppearanceState state, Func<string, CheckBoxProps, Node> checkBox)
        => checkBox(CancelInoFlowsKey, new CheckBoxProps(
            "Also cancel Ino's running flows (cannot be undone)",
            AutomationName: "Also cancel Ino's running flows",
            IsOn: state.CancelInoFlows));

    // Stop Ino: the brain owner's kill switch. Stopped, it says since when and offers Resume; running, it offers Stop, which a
    // second click confirms. Flows the stop cancelled stay cancelled after Resume, and the copy says so.
    private static Node RenderInoStopSection(GeneralAppearanceState state, Func<string, CheckBoxProps, Node> checkBox)
    {
        if (state.InoStopped is { } stopped)
        {
            var since = $"Stopped since {stopped.At.ToUniversalTime().ToString("d MMM, HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture)}";
            return SettingsSection("ino-stop", "Ino",
            [
                SettingRow("danger:ino-stopped", "Ino is stopped",
                    stopped.CancelledFlows
                        ? "Resume lets Ino start flows and answer again. The flows this stop cancelled stay cancelled; start them again if you need them."
                        : "Resume lets Ino start flows and answer again. Flows that were waiting carry on.",
                    control: PrimaryButton("Resume Ino", Icons.Play)
                        .Key("danger:resume-ino")
                        .Small()
                        .Sends(new SettingsResumeIno()),
                    below: VStack(Space.Xs)[
                        StatusPill(StatusKind.Error, since),
                        // Read-only while stopped: it records what this stop did to the flows that were running.
                        checkBox(CancelInoFlowsKey, new CheckBoxProps(
                            stopped.CancelledFlows ? "Ino's running flows were cancelled" : "Ino's running flows were kept",
                            IsEnabled: false,
                            AutomationName: "Also cancel Ino's running flows",
                            IsOn: stopped.CancelledFlows))
                    ]),
            ], description: "Ino is stopped: it starts no flows, takes no turns and does nothing on its own.");
        }

        if (state.ConfirmingInoStop)
        {
            return SettingsSection("ino-stop", "Stop Ino?",
            [
                SettingRow("danger:ino-confirm", "Confirm stop",
                    "Ino stops starting flows, taking turns and acting on its own until you resume it.",
                    below: VStack(Space.Sm)[
                        CancelFlowsCheckBox(state, checkBox),
                        state.CancelInoFlows
                            ? StatusPill(StatusKind.Error, "Ino's running flows will be cancelled. This cannot be undone: Resume does not restart them.")
                            : StatusPill(StatusKind.Idle, "Running flows are kept and wait at their next step."),
                        HStack(Space.Sm)[
                            DangerButton(state.CancelInoFlows ? "Stop Ino and cancel flows" : "Stop Ino now", "power-off")
                                .Key("danger:stop-ino-confirm")
                                .Small()
                                .Sends(new SettingsStopIno(state.CancelInoFlows, Confirmed: true)),
                            Button("Keep Ino running", "x")
                                .Key("danger:stop-ino-dismiss")
                                .Small()
                                .Sends(new SettingsDismissStopIno())
                        ]
                    ]),
            ]);
        }

        return SettingsSection("ino-stop", "Ino",
        [
            SettingRow("danger:ino-running", "Kill switch",
                "Stop Ino from starting flows, taking turns and acting on its own. Only you, the brain's owner, can stop or resume it.",
                control: DangerButton("Stop Ino", "power-off")
                    .Key("danger:stop-ino")
                    .Small()
                    .Sends(new SettingsStopIno(state.CancelInoFlows)),
                below: CancelFlowsCheckBox(state, checkBox)),
        ]);
    }
}
