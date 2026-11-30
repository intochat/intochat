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
    public static Node RenderAppsSection(WorkspacePrivacySettingsState state, string? subPage)
    {
        if (string.Equals(subPage, "memory", StringComparison.OrdinalIgnoreCase))
        {
            return SettingsViewRenderer.DetailSubPage(
                "Apps / MemoryPage",
                "MemoryPage · Ino Episodic & Semantic Memory",
                "Ino Memory Store · Inspect and manage facts recalled by neuron://local/memory.",
                [
                    ["Neuron URI", "neuron://local/memory"],
                    ["Store", "Ino Memory Store"],
                    ["Status", "Active · Recall top-3 episodes per turn"],
                    ["Retention policy", "Gate 2.0 ApprovalCard required for deletion"],
                ],
                "back-to-apps",
                "Back to Apps");
        }

        if (!string.IsNullOrWhiteSpace(subPage))
        {
            return SettingsViewRenderer.DetailSubPage(
                $"Apps / {subPage}",
                $"AppPage · {subPage}",
                $"Manifest, permissions, and sandbox isolation for neuron://local/apps/{subPage}.",
                [
                    ["App key", subPage],
                    ["Neuron URI", $"neuron://local/apps/{subPage}"],
                    ["Write gate", "Gate 2.0 ApprovalCard enforced"],
                ],
                "back-to-apps",
                "Back to Apps");
        }

        var unitButtons = (state.DeployedUnits ?? [])
            .Select((alias, idx) => Button($"Unit · {alias}", "cpu")
                .Key($"inspect-unit-{idx}-{alias}")
                .Small()
                .Sends(new SettingsNavigate("apps", alias))
                .ToNode())
            .ToArray();

        return Surface(SurfaceKind.Elevated, "Apps", "Installed Smart Apps, deployed Synapse units, and capability grants")
            .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
            VStack(Space.Md)[
                HStack(Space.Sm)[
                    StatusPill(StatusKind.Done, "Sandbox verified"),
                    StatusPill(StatusKind.Idle, $"{(state.DeployedUnits ?? []).Count} deployed unit(s)")
                ],
                HStack(Space.Sm)[
                    PrimaryButton("Inspect Ino app", Icons.Sparkles)
                        .Key("apps:inspect-ino")
                        .Small()
                        .Sends(new SettingsNavigate("apps", "ino")),
                    Button("Inspect Creator app", "wand-sparkles")
                        .Key("apps:inspect-creator")
                        .Small()
                        .Sends(new SettingsNavigate("apps", "creator")),
                    Button("Ino MemoryPage", "brain")
                        .Key("apps:inspect-memory")
                        .Small()
                        .Sends(new SettingsNavigate("apps", "memory")),
                    Button("Install from link", "package-plus")
                        .Key("apps:install-link")
                        .Small()
                        .Sends(new SettingsNavigate("apps", "", "install-link"))
                ],
                unitButtons.Length > 0
                    ? HStack(Space.Sm, unitButtons).ToNode()
                    : MutedText("No custom Synapse units deployed yet.").ToNode()
            ]
        ];
    }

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

        return Surface(SurfaceKind.Elevated, "Variables and secrets", "Key-value configuration scoped across local, brain, and system — secret values are always redacted")
            .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
            VStack(Space.Md)[
                StatusPill(StatusKind.Done, $"{rows.Length} scoped entries"),
                Table("Variables & secrets", ["Key", "Value", "Scope"], rows, sourceNeuronUri: "neuron://local/os.settings/settings")
            ]
        ];
    }

    public static Node RenderBillingSection(ModelsBillingSettingsState state) =>
        Surface(SurfaceKind.Elevated, "Billing & Usage", "Real-time token consumption, credit balance, and Rule-guarded monthly spend caps")
            .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
            VStack(Space.Md)[
                HStack(Space.Sm)[
                    StatusPill(
                        state.ComputeBudgetExceeded ? StatusKind.Error : StatusKind.Done,
                        state.ComputeBudgetExceeded ? "Monthly cap exceeded" : "Within monthly cap"),
                    MutedText(state.ComputeRowsSummary).Tabular()
                ],
                Grid(3, Space.Md)[
                    StatCard("bill-credits", "Metered spend", state.ComputeSpendUsd, state.ComputeRowsSummary, state.ComputeBudgetExceeded ? BadgeTone.Error : BadgeTone.Done, "wallet"),
                    StatCard("bill-tokens", "Default model", state.DefaultModel, "Active routing", BadgeTone.Accent, "cpu"),
                    StatCard("bill-limit", "Monthly cap", state.ComputeBudgetUsd, state.ComputeBudgetExceeded ? "Cap exceeded" : "Within cap", state.ComputeBudgetExceeded ? BadgeTone.Error : BadgeTone.Neutral, "gauge")
                ],
                HStack(Space.Sm)[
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
                ]
            ]
        ];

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

            var detailChildren = new List<Node>
            {
                Heading($"PersonPage · {displayLabel}", 3, "Individual role, connection permissions, and friend access"),
                Table(displayLabel, ["Property", "Value"],
                [
                    ["Member", displayLabel],
                    ["Role", isOwner ? "Owner · Full brain administration" : "Friend · Cross-brain E2EE peer"],
                    ["Write policy", isOwner ? "Gate 2.0 ApprovalCard required" : "Scoped to offered resources only"],
                ]),
            };

            if (!isOwner)
            {
                detailChildren.Add(HStack(Space.Sm)[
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
                ]);
            }

            detailChildren.Add(HStack(Space.Sm)[
                Button("Back to People & Team", "arrow-left")
                    .Key("back-to-team")
                    .Small()
                    .Sends(new SettingsGoBack())
                    .ToNode()
            ]);

            return Surface(SurfaceKind.Elevated, $"People & Team / {displayLabel}", "Connection permissions and member controls")
                .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
                VStack(Space.Md, [.. detailChildren])
            ];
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

        var sectionNodes = new List<Node> { StatusPill(StatusKind.Done, $"{memberRows.Length} member(s)") };
        if (!string.IsNullOrWhiteSpace(state.TeamError)) { sectionNodes.Add(Banner("People & Team", state.TeamError, tone: "error")); }

        var codeChildren = new List<Node>
        {
            HStack(Space.Sm)[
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
            ],
        };
        codeChildren.Add(SettingsControls.FriendHandleForm(children));
        codeChildren.Add(SettingsControls.FriendRedeemForm(children));
        if (!string.IsNullOrWhiteSpace(state.ActiveFriendCode)) { codeChildren.Add(Banner("Active 24h friend code", state.ActiveFriendCode, tone: "done")); }
        if (!string.IsNullOrWhiteSpace(state.HandleLookupResult)) { codeChildren.Add(MutedText($"Lookup: {state.HandleLookupResult}")); }

        sectionNodes.Add(Card("Friend codes & @handle lookup", "Mint or redeem a 24h friend code to establish an E2EE cross-brain peer connection")
            .Style(OsMixStyles.Card())[VStack(Space.Sm, [.. codeChildren])]);
        sectionNodes.Add(Table("People & Team", ["Member", "Role", "Status"], memberRows, sourceNeuronUri: "neuron://local/identity/directory"));
        if (rosterActions.Length > 0) { sectionNodes.Add(HStack(Space.Xs, rosterActions)); }
        sectionNodes.Add(Card("Ino and apps act as the person who asked", "Nobody gets more access than their connection allows. Friends only reach explicitly offered rooms, posts, and [Shareable] mini-apps.").Style(OsMixStyles.Card()));

        return Surface(SurfaceKind.Elevated, "People & Team", "Manage friends, 24h friend codes, @handle lookup, roles, and connection permissions")
            .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
            VStack(Space.Md, [.. sectionNodes])
        ];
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

        return Surface(SurfaceKind.Elevated, "Notifications", "Choose which neural events alert you and review pending approvals")
            .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
            VStack(Space.Md, [
                HStack(Space.Sm)[
                    StatusPill(
                        pending.Count > 0 ? StatusKind.NeedsYou : StatusKind.Done,
                        pending.Count > 0 ? $"{pending.Count} awaiting approval" : "No pending approvals")
                ],
                SettingsControls.ToggleSwitch(children, state.Variables, "notify-approvals", "Needs you · ApprovalCards waiting for confirmation", state.NotifyApprovals),
                SettingsControls.ToggleSwitch(children, state.Variables, "notify-jobs", "Background jobs & long-running agent completions", state.NotifyBackgroundJobs),
                SettingsControls.ToggleSwitch(children, state.Variables, "notify-connections", "Connection expirations & health probe failures", state.NotifyConnectionHealth),
                SettingsControls.ToggleSwitch(children, state.Variables, "quiet-hours", "Quiet hours schedule (22:00 – 07:00)", state.QuietHoursEnabled),
                .. approvalCards,
            ])
        ];
    }

    public static Node RenderKeyboardSection() =>
        Surface(SurfaceKind.Elevated, "Keyboard", "Global hotkeys across Desktop, Conversation, and Editor")
            .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
            Table(
                "Keyboard shortcuts",
                ["Scope", "Action", "Shortcut"],
                [
                    ["Desktop", "Open command palette", "Ctrl+K / ⌘K"],
                    ["Desktop", "Switch recent windows", "Alt+` / ⌥`"],
                    ["Settings", "Dismiss modal sheet or clear search", "Esc"],
                ],
                sourceNeuronUri: "neuron://local/apps/settings#keyboard")
        ];

    // The Danger zone's controlled check box: also cancel Ino's running flows when it is stopped.
    public const string CancelInoFlowsKey = "danger-stop-ino-cancel-flows";

    public static Node RenderDangerSection(GeneralAppearanceState state, Func<string, CheckBoxProps, Node> checkBox) =>
        Surface(SurfaceKind.Elevated, "Danger zone", "Stop Ino, portable brain archive export/restore and irreversible account actions")
            .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
            VStack(Space.Md)[
                StatusPill(StatusKind.NeedsYou, "Two-step confirmation enforced on destructive actions"),
                RenderInoStopCard(state, checkBox),
                string.IsNullOrWhiteSpace(state.ExportedArchiveJson)
                    ? null
                    : CodeBlock("Exported brain archive", state.ExportedArchiveJson, "json"),
                HStack(Space.Sm)[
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
                ]
            ]
        ];

    // The cancel-flows choice is mounted in every state of the card (a child that comes and goes is read after it is gone), so
    // it can still be changed in the confirmation, and while stopped it shows, read-only, what the stop did.
    private static Node CancelFlowsCheckBox(GeneralAppearanceState state, Func<string, CheckBoxProps, Node> checkBox)
        => checkBox(CancelInoFlowsKey, new CheckBoxProps(
            "Also cancel Ino's running flows (cannot be undone)",
            AutomationName: "Also cancel Ino's running flows",
            IsOn: state.CancelInoFlows));

    // Stop Ino: the brain owner's kill switch. Stopped, it says since when and offers Resume; running, it offers Stop, which a
    // second click confirms. Flows the stop cancelled stay cancelled after Resume, and the copy says so.
    private static Node RenderInoStopCard(GeneralAppearanceState state, Func<string, CheckBoxProps, Node> checkBox)
    {
        if (state.InoStopped is { } stopped)
        {
            var since = $"Stopped since {stopped.At.ToUniversalTime().ToString("d MMM, HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture)}";
            return Card("Ino", "Ino is stopped: it starts no flows, takes no turns and does nothing on its own.")
                .Style(OsMixStyles.Card())[
                VStack(Space.Sm)[
                    StatusPill(StatusKind.Error, since),
                    // Read-only while stopped: it records what this stop did to the flows that were running.
                    checkBox(CancelInoFlowsKey, new CheckBoxProps(
                        stopped.CancelledFlows ? "Ino's running flows were cancelled" : "Ino's running flows were kept",
                        IsEnabled: false,
                        AutomationName: "Also cancel Ino's running flows",
                        IsOn: stopped.CancelledFlows)),
                    MutedText(stopped.CancelledFlows
                        ? "Resume lets Ino start flows and answer again. The flows this stop cancelled stay cancelled; start them again if you need them."
                        : "Resume lets Ino start flows and answer again. Flows that were waiting carry on."),
                    HStack(Space.Sm)[
                        PrimaryButton("Resume Ino", Icons.Play)
                            .Key("danger:resume-ino")
                            .Small()
                            .Sends(new SettingsResumeIno())
                    ]
                ]
            ];
        }

        if (state.ConfirmingInoStop)
        {
            return Card("Stop Ino?", "Ino stops starting flows, taking turns and acting on its own until you resume it.")
                .Style(OsMixStyles.Card(elevated: true))[
                VStack(Space.Sm)[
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
                ]
            ];
        }

        return Card("Ino", "Stop Ino from starting flows, taking turns and acting on its own. Only you, the brain's owner, can stop or resume it.")
            .Style(OsMixStyles.Card())[
            VStack(Space.Sm)[
                CancelFlowsCheckBox(state, checkBox),
                HStack(Space.Sm)[
                    DangerButton("Stop Ino", "power-off")
                        .Key("danger:stop-ino")
                        .Small()
                        .Sends(new SettingsStopIno(state.CancelInoFlows))
                ]
            ]
        ];
    }
}
