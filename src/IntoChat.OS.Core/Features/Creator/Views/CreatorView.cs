using System.Globalization;
using DigitalBrain;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Host.Visuals;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;
using AppRef = IntoChat.OS.Host.Primitives.AppRef;

namespace IntoChat.OS.Apps.Creator;

public static class CreatorView
{
    public const string App = "creator";
    public const string ToggleStateGraphTarget = "view:state-graph";

    // Child keys of Creator's control.tabStrip selectors: the studio lens / graph mode in the toolbar, the skill studio tab strip,
    // and the live preview's viewport width.
    public const string GraphModeKey = "creator-graph-mode";
    public const string ViewportKey = "creator-viewport";
    public const string SkillTabsKey = "creator-skill-tabs";

    // Child keys of the time-travel slider (control.slider), the inspector's tab strip (control.tabStrip) and its signals table
    // (control.queryTable). Creator owns the cursor, the tab and the rows; each child only signals the person's change.
    public const string ReplaySliderKey = "creator-replay";
    public const string InspectorTabsKey = "creator-inspector-tabs";
    public const string InspectorSignalsKey = "creator-signals";
    public const string ExportWizardStepperKey = "creator-export-stepper";

    // What the Creator view needs from its screen to draw a control child: only the screen can render one. A view drawn without the
    // screen (a static render) has no children and leaves them out.
    public sealed record Children(
        Func<string, TabStripProps, Node> TabStrip,
        Func<string, SliderProps, Node> Slider,
        Func<string, QueryTableProps, Node> Table,
        Func<string, SearchBoxProps, Node>? SearchBox = null,
        Func<string, StepperProps, Node>? Stepper = null);

    public static View Render(
        CreatorWorkspaceState state,
        BrainTopology topology,
        Approval[] approvals,
        Inspection inspection,
        IReadOnlyList<TraceHop>? timelineHops = null,
        CreatorSynapseDefinition[]? synapses = null,
        string transition = "",
        DeployedSource[]? deployedUnits = null,
        Children? children = null)
        => new("Creator", RenderNode(state, topology, approvals, inspection, timelineHops ?? inspection.Hops, synapses, transition, deployedUnits, children));

    public static Node RenderNode(
        CreatorWorkspaceState state,
        BrainTopology topology,
        Approval[] approvals,
        Inspection inspection,
        IReadOnlyList<TraceHop> timelineHops,
        CreatorSynapseDefinition[]? synapses = null,
        string transition = "",
        DeployedSource[]? deployedUnits = null,
        Children? children = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(timelineHops);

        var isSkillsStudio = state.Selected is null
            && !state.ShowStateGraph
            && !state.ShowTopologyLens
            && state.CanvasMode == "brain"
            && timelineHops.Count == 0;

        var toolbar = TopToolbar(state, timelineHops, children, isSkillsStudio);
        var left = LeftPane(state, topology, approvals, synapses, deployedUnits, isSkillsStudio, children);
        var center = CenterPane(state, topology, inspection, timelineHops, children, isSkillsStudio);
        var right = isSkillsStudio && approvals.Length == 0
            ? null
            : CreatorInspector.Render(state, inspection, timelineHops, approvals, children);

        return AppShell(
            key: "creator-shell",
            sidebar: left,
            body: center,
            toolbar: toolbar,
            inspector: right,
            automationName: "Creator Skills Studio",
            transition: transition);
    }

    public static Node TopToolbar(
        CreatorWorkspaceState state,
        IReadOnlyList<TraceHop> timelineHops,
        Children? children = null,
        bool isSkillsStudio = false)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(timelineHops);

        var activeLens = isSkillsStudio
            ? "skills"
            : (state.ShowStateGraph || state.CanvasMode == "state" ? "state" : "brain");
        var lensSwitcher = children?.TabStrip(GraphModeKey, new TabStripProps(
            [
                new("skills", "Skills"),
                new("brain", "Brain"),
                new("state", "State Graph"),
            ],
            AutomationName: "Studio lens",
            SelectedId: activeLens));

        if (isSkillsStudio)
        {
            var activeBehavior = state.ActiveBehavior;
            var behaviorId = activeBehavior?.ScriptId ?? CreatorBehaviorCatalog.DefaultRouterId;
            var hasPendingConsent = activeBehavior?.PendingRevision is not null
                || (!string.IsNullOrWhiteSpace(state.PendingMountConsentPlanId)
                    && string.Equals(state.PendingMountConsentScriptId, behaviorId, StringComparison.Ordinal));
            var obs = state.Observatory;
            var statusLabel = hasPendingConsent
                ? "Needs Approval"
                : obs.LatestEvalPassed && obs.LatestEvalPassAt1 is { } passAt1
                    ? string.Create(CultureInfo.InvariantCulture, $"{passAt1:P0} Pass@1")
                    : activeBehavior is { IsMounted: true } mounted
                        ? string.Create(CultureInfo.InvariantCulture, $"Active · v{Math.Max(1, mounted.Version)}")
                        : "Draft";
            var statusKind = hasPendingConsent
                ? StatusKind.NeedsYou
                : activeBehavior is { IsMounted: true, MountStatus: BehaviorMountStatus.Faulted }
                    ? StatusKind.Error
                    : activeBehavior is { IsMounted: true } || obs.LatestEvalPassed
                        ? StatusKind.Done
                        : StatusKind.Idle;
            var statusChip = StatusWord(statusKind, statusLabel);
            var mountLabel = activeBehavior is { IsMounted: true } ? "Remount" : "Mount";

            return HStack(Space.Sm)[
                lensSwitcher,
                statusChip,
                GhostButton(state.ShowTelemetryDrawer ? "Hide Telemetry" : "Telemetry", "activity")
                    .Key("creator:obs:toggle")
                    .Small()
                    .Sends(new CreatorToggleTelemetryDrawer(!state.ShowTelemetryDrawer)),
                FlexSpacer(),
                OverflowSafeActionRow(
                [
                    SoftButton("Run", Icons.Play)
                        .Key("behavior-run-scenarios")
                        .Small()
                        .Shortcut("⌘↵")
                        .Sends(new CreatorRunScenarios(behaviorId))
                        .ToNode(),
                    (hasPendingConsent
                        ? PrimaryButton("Approve & Mount", Icons.Check)
                            .Key("behavior-approve-skill")
                            .Small()
                            .Shortcut("⌘M")
                            .Sends(new CreatorApproveSkill(behaviorId))
                        : PrimaryButton(mountLabel, "zap")
                            .Key("behavior-hot-mount")
                            .Small()
                            .Shortcut("⌘M")
                            .Sends(new CreatorHotMountBehavior(behaviorId, activeBehavior?.ExperienceId)))
                        .ToNode(),
                    GhostButton("Publish", "package")
                        .Key("behavior-share-experience")
                        .Small()
                        .Shortcut("⌘⇧P")
                        .Sends(new CreatorOpenShareExperienceSheet(activeBehavior?.ExperienceId))
                        .ToNode(),
                    LinkButton("Marketplace ↗", "store")
                        .Key("open-marketplace-studio")
                        .Small()
                        .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("marketplace", "experiences").Arg)
                        .ToNode(),
                    LinkButton("Ask @ino ↗", Icons.Sparkles)
                        .Key("ask-ino-skill")
                        .Small()
                        .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("ino").Arg)
                        .ToNode(),
                ], maxVisible: 3, overflowLabel: "More", automationName: "Creator studio actions")
            ];
        }

        var steps = ReplayScript.Steps(timelineHops);
        var hasEvents = steps.Length > 0;
        var cursorReadout = ReplayScript.FormatCursorReadout(state.ReplayCursor, steps.Length);
        var toggleLabel = state.IsReplayActive ? "Live" : "Replay";
        var toggleIcon = state.IsReplayActive ? "play" : "pause";
        var activeContextWord = state.Selected switch
        {
            { Kind: Selection.Pulse, Id: { Length: > 0 } pid } => StatusWord(
                state.IsReplayActive ? StatusKind.Working : StatusKind.Done,
                $"Trace · {pid}"),
            { Kind: Selection.Edge } => StatusWord(StatusKind.Idle, "Signal Edge"),
            { Kind: Selection.Node, Id: { Length: > 0 } nid } => StatusWord(
                StatusKind.Done,
                BrainGraph.AliasOf(nid) ?? nid),
            _ => StatusWord(
                activeLens == "state" ? StatusKind.Done : StatusKind.Idle,
                activeLens == "state" ? "State Space" : "Live Topology"),
        };

        Node[] items =
        [
            // Zero spacers preserve deterministic extent indices when rendered statically without a live Screen host.
            lensSwitcher ?? new Spacer(0),
            activeContextWord,
            FlexSpacer(),
            Button("First", "chevrons-left")
                .Key("replay-first")
                .Small()
                .Disabled(!hasEvents)
                .Sends(new CreatorReplay("first")),
            Button("Prev", "chevron-left")
                .Key("replay-prev")
                .Small()
                .Disabled(!hasEvents)
                .Sends(new CreatorReplay("prev")),
            PrimaryButton(toggleLabel, toggleIcon)
                .Key("replay-toggle")
                .Small()
                .Disabled(!hasEvents && !state.IsReplayActive)
                .Sends(new CreatorReplay("toggle")),
            Button("Next", "chevron-right")
                .Key("replay-next")
                .Small()
                .Disabled(!hasEvents)
                .Sends(new CreatorReplay("next")),
            Button("Last", "chevrons-right")
                .Key("replay-last")
                .Small()
                .Disabled(!hasEvents)
                .Sends(new CreatorReplay("last")),
            GhostButton("Stop", "radio")
                .Key("replay-live")
                .Small()
                .Disabled(!state.IsReplayActive)
                .Sends(new CreatorReplay("stop")),
            children?.Slider(ReplaySliderKey, ReplaySliderOf(state, steps.Length)) ?? new Spacer(0),
            StatusWord(state.IsReplayActive ? StatusKind.Working : StatusKind.Idle, cursorReadout),
            GhostButton(cursorReadout, "history")
                .Key("replay-cursor-readout")
                .Small()
                .Sends(new CreatorReplay("toggle")),
            LinkButton("Open Tasks ↗", Icons.Sparkles)
                .Key("open-tasks-studio")
                .Small()
                .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("tasks", state.ActiveRunId).Arg)
                .ToButton(),
        ];

        // Extent index 9 gives the replay slider child a compact 144px inline width inside the single <=44px row.
        double[] extents = [0, 0, 0, 0, 0, 0, 0, 0, 0, 144, 0, 0, 0];
        var brainRow = new Row(items) { Gap = Space.Sm, Extents = extents };
        return state.ShowTelemetryDrawer
            ? VStack(Space.Xs, brainRow, TelemetryDrawer(state, state.ActiveBehavior?.ScriptId, state.ActiveBehavior?.ExperienceId))
            : brainRow;
    }

    internal static Node TelemetryDrawer(CreatorWorkspaceState state, string? scriptId, string? experienceId)
    {
        var obs = state.Observatory;
        var targetSkillId = !string.IsNullOrWhiteSpace(experienceId)
            ? experienceId
            : (!string.IsNullOrWhiteSpace(scriptId) ? scriptId : obs.LatestEvalSkillId);
        var evalLabel = obs.LatestEvalSkillId is { Length: > 0 } && obs.LatestEvalPassAt1 is { } passAt1
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"Eval · {obs.LatestEvalSkillId} {passAt1:P0} Pass@1 (ECE {obs.LatestEvalEce ?? 0.0:0.000}, S1 {obs.LatestEvalOffloadRatio ?? 0.0:P0})")
            : "Eval · Ready to verify";
        var giLabel = string.Create(
            CultureInfo.InvariantCulture,
            $"GI · S1 {obs.System1OffloadPercent:0.#}% · D_B {obs.FractalDimension:0.##} · {obs.PromotedRuleCount} rules · {obs.KnotCount} knots");

        return Surface(SurfaceKind.Elevated, padding: 12)[
            VStack(Space.Xs)[
                HStack(Space.Sm)[
                    MutedText(giLabel),
                    MutedText("·"),
                    MutedText(evalLabel),
                    obs.ExportedBundleStatus is { Length: > 0 } exportStatus
                        ? StatusWord(StatusKind.Done, exportStatus)
                        : null,
                    FlexSpacer(),
                    GhostButton("Refresh Telemetry", Icons.Sparkles)
                        .Key("creator:obs:refresh")
                        .Small()
                        .Sends(new CreatorRefreshObservatory()),
                    SoftButton("Export .intochatskill", "package")
                        .Key("creator:obs:pack-skill")
                        .Small()
                        .Sends(new CreatorPackSkill(targetSkillId, PublishToMarketplace: true)),
                    GhostButton("Hide", "x")
                        .Key("creator:obs:close")
                        .Small()
                        .Sends(new CreatorToggleTelemetryDrawer(false))
                ]
            ]
        ];
    }

    // Creator owns the cursor: the slider draws it (step n of the timeline is value n) and signals where the person let go.
    public static SliderProps ReplaySliderOf(CreatorWorkspaceState state, int stepCount)
    {
        ArgumentNullException.ThrowIfNull(state);
        var cursor = state.ReplayCursor is { } c && stepCount > 0 ? Math.Clamp(c, 0, stepCount - 1) : (long?)null;
        var min = stepCount >= 2 ? 1d : 0d;
        var max = stepCount >= 2 ? stepCount : 1d;
        var value = stepCount == 0 ? 0d : cursor is { } at ? at + 1d : stepCount;
        return new SliderProps(
            ReplayScript.FormatCursorReadout(cursor, stepCount),
            Min: min,
            Max: max,
            Step: 1,
            IsEnabled: stepCount > 0,
            AutomationName: "Replay timeline",
            Value: value);
    }

    public static Node LeftPane(
        CreatorWorkspaceState state,
        BrainTopology topology,
        Approval[] approvals,
        CreatorSynapseDefinition[]? synapses = null,
        DeployedSource[]? deployedUnits = null,
        bool isSkillsStudio = false,
        Children? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(approvals);

        Node searchNode = controls?.SearchBox is { } searchBox
            ? searchBox("creator-skill-search", new SearchBoxProps(
                Placeholder: "Filter skills…",
                Value: state.SkillSearchQuery,
                AutomationName: "Filter skills",
                OnSearch: Sends(new CreatorSearchSkills())))
            : SearchField("Filter skills…")
                .Key("creator:skill-search")
                .NoLabel()
                .Value(state.SkillSearchQuery)
                .SendsOnChange(Sends(new CreatorSearchSkills()));

        var children = new List<Node>
        {
            HStack(Space.Sm)[
                SectionHeader("Skills"),
                FlexSpacer(),
                GhostButton("New", Icons.Plus)
                    .Key("behavior-new")
                    .Small()
                    .Sends(new CreatorNewBehavior())
            ],
            searchNode,
        };

        // Reactive Skills (ISkill + IBehaviorHost), grouped cleanly by Needs Approval, Active Skills, and Built-in (@ino).
        var query = state.SkillSearchQuery?.Trim() ?? string.Empty;
        var behaviors = (state.Behaviors.Length > 0 ? state.Behaviors : CreatorBehaviorCatalog.BuiltInBehaviors())
            .DistinctBy(static b => b.ScriptId, StringComparer.Ordinal)
            .Where(b => query.Length == 0
                || b.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || b.ScriptId.Contains(query, StringComparison.OrdinalIgnoreCase)
                || b.ExperienceId.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(32)
            .ToArray();

        var attentionSkills = behaviors.Where(static b => b.NeedsAttention).ToArray();
        var activeCustomSkills = behaviors.Where(static b => !b.NeedsAttention && !b.IsSystemSkill).ToArray();
        var systemSkills = behaviors.Where(static b => !b.NeedsAttention && b.IsSystemSkill).ToArray();

        if (attentionSkills.Length > 0)
        {
            children.Add(SectionHeader("Needs Approval"));
            foreach (var b in attentionSkills)
            {
                children.Add(RenderSkillNavItem(state, b, isSkillsStudio));
            }
        }

        if (activeCustomSkills.Length > 0)
        {
            children.Add(SectionHeader("Active Skills"));
            foreach (var b in activeCustomSkills)
            {
                children.Add(RenderSkillNavItem(state, b, isSkillsStudio));
            }
        }

        if (systemSkills.Length > 0)
        {
            children.Add(SectionHeader("Built-in (@ino)"));
            foreach (var b in systemSkills)
            {
                children.Add(RenderSkillNavItem(state, b, isSkillsStudio));
            }
        }

        if (behaviors.Length == 0)
        {
            children.Add(Empty(
                "No Matching Skills",
                query.Length > 0
                    ? $"Nothing in your workspace matched '{query}'."
                    : "Author your first reactive C# skill with a paired BDD .feature spec.",
                Button("New Skill", Icons.Plus)
                    .Key("behavior-new-empty")
                    .Small()
                    .Sends(new CreatorNewBehavior())
                    .ToButton()));
        }

        if (isSkillsStudio)
        {
            if (approvals.Length > 0)
            {
                children.Add(StatusWord(StatusKind.NeedsYou, string.Create(CultureInfo.InvariantCulture, $"{approvals.Length} Approval(s)")));
            }

            return new Column([.. children]) { Gap = Space.Sm, Padding = Space.Sm };
        }

        // Brain / State Graph inspection mode: surface Held Cursors, Graph & Controls, Units, and non-duplicate Synapses.
        var mountedScriptIds = new HashSet<string>(
            (state.Behaviors.Length > 0 ? state.Behaviors : CreatorBehaviorCatalog.BuiltInBehaviors()).Select(static b => b.ScriptId),
            StringComparer.Ordinal);
        var scriptNodes = topology.Nodes
            .Where(n => n.Role == BrainGraph.Script && !IsInternalOrMountedScriptNode(n.Label, mountedScriptIds))
            .Take(12)
            .ToArray();
        if (scriptNodes.Length > 0)
        {
            children.Add(SectionHeader("Held Cursors"));
            foreach (var script in scriptNodes)
            {
                var isSelected = state.Selected is { Kind: Selection.Node } sel && sel.Id == script.Id;
                children.Add(NavItem(
                    key: $"script:{script.Id}",
                    label: script.Label,
                    icon: "terminal",
                    action: BrainGraph.NodeKey(script.Id),
                    selected: isSelected,
                    badge: $"{script.Cursor}/{script.Head}",
                    command: Sends(new CreatorSelect(BrainGraph.NodeKey(script.Id))),
                    subtitle: script.Subtitle));
            }
        }

        var controlNodes = topology.Nodes
            .Where(n => n.Role == BrainGraph.Control)
            .Take(12)
            .ToArray();
        if (topology.RelateGraph is not null || controlNodes.Length > 0)
        {
            children.Add(SectionHeader("Graph & Controls"));
            if (topology.RelateGraph is { } relate)
            {
                var relateBadge = relate.IsAvailable ? $"{relate.NodeCount}N · {relate.RelationshipCount}R" : "offline";
                children.Add(NavItem(
                    key: "relate:db",
                    label: "RelateDB",
                    icon: "database",
                    action: BrainGraph.NodeKey("relate.db"),
                    selected: state.Selected is { Kind: Selection.Node } sel && sel.Id == "relate.db",
                    badge: relateBadge,
                    command: Sends(new CreatorSelect(BrainGraph.NodeKey("relate.db")))));
            }
            foreach (var ctrl in controlNodes)
            {
                var isSelected = state.Selected is { Kind: Selection.Node } sel && sel.Id == ctrl.Id;
                children.Add(NavItem(
                    key: $"control:{ctrl.Id}",
                    label: ctrl.Label,
                    icon: "sliders",
                    action: BrainGraph.NodeKey(ctrl.Id),
                    selected: isSelected,
                    badge: "control",
                    command: Sends(new CreatorSelect(BrainGraph.NodeKey(ctrl.Id)))));
            }
        }

        var unitNodes = topology.Nodes
            .Where(n => n.Role == BrainGraph.Unit)
            .Take(12)
            .ToArray();
        var knownAliases = new HashSet<string>(
            unitNodes.Select(n => BrainGraph.AliasOf(n.Id) ?? n.Id),
            StringComparer.Ordinal);
        var extraDeployed = (deployedUnits ?? [])
            .Select(u => (Unit: u, Alias: u.Aliases.FirstOrDefault() ?? u.SourceKey))
            .Where(x => !string.IsNullOrWhiteSpace(x.Alias) && !mountedScriptIds.Contains(x.Alias) && knownAliases.Add(x.Alias))
            .Take(12)
            .ToArray();
        if (unitNodes.Length > 0 || extraDeployed.Length > 0)
        {
            children.Add(SectionHeader("Units"));
            foreach (var node in unitNodes)
            {
                var alias = BrainGraph.AliasOf(node.Id) ?? node.Id;
                var isSelected = state.Selected is { Kind: Selection.Node } sel && sel.Id == node.Id;
                children.Add(NavItem(
                    key: $"unit:{node.Id}",
                    label: alias,
                    icon: "cpu",
                    action: BrainGraph.NodeKey(node.Id),
                    selected: isSelected,
                    command: Sends(new CreatorSelect(BrainGraph.NodeKey(node.Id))),
                    subtitle: node.Id));
            }

            foreach (var (deployed, alias) in extraDeployed)
            {
                var synKey = $"{Selection.SynapsePrefix}{alias}";
                var isSelected = state.Selected is { Kind: Selection.Node } sel
                    && (string.Equals(sel.Id, synKey, StringComparison.Ordinal)
                        || string.Equals(sel.Id, $"{Selection.SynapsePrefix}reaction:{alias}", StringComparison.Ordinal));
                children.Add(NavItem(
                    key: $"unit:{alias}",
                    label: alias,
                    icon: "cpu",
                    action: synKey,
                    selected: isSelected,
                    badge: deployed.Status.ToString(),
                    command: Sends(new CreatorSelect(synKey))));
            }
        }

        var nonBehaviorSynapses = (synapses ?? [])
            .OrderBy(static s => s.Name, StringComparer.Ordinal)
            .Take(8)
            .ToArray();
        if (nonBehaviorSynapses.Length > 0)
        {
            children.Add(SectionHeader("Synapses"));
            foreach (var synapse in nonBehaviorSynapses)
            {
                var synTarget = $"{Selection.SynapsePrefix}{synapse.Id}";
                var isSelectedSynapse = state.Selected is { Kind: Selection.Node } sel
                    && (string.Equals(sel.Id, synTarget, StringComparison.Ordinal)
                        || string.Equals(BrainGraph.AliasOf(sel.Id), synapse.Name, StringComparison.Ordinal));
                var badge = synapse.LastRun
                    ?? (synapse.Runs > 0 ? string.Create(CultureInfo.InvariantCulture, $"{synapse.Runs}x") : null);
                children.Add(NavItem(
                    key: $"synapse:{synapse.Id}",
                    label: $"{synapse.Name} · {synapse.Form}",
                    icon: IconForSynapseForm(synapse.Form),
                    action: synTarget,
                    selected: isSelectedSynapse,
                    badge: badge,
                    command: Sends(new CreatorSelect(synTarget)),
                    subtitle: synapse.Description));
            }
        }

        if (approvals.Length > 0 || !string.IsNullOrWhiteSpace(state.Status))
        {
            children.Add(HStack(Space.Sm)[
                StatusWord(
                    approvals.Length > 0 ? StatusKind.NeedsYou : (state.IsReplayActive ? StatusKind.Working : StatusKind.Idle),
                    approvals.Length > 0 ? $"{approvals.Length} Approval(s)" : (state.IsReplayActive ? "Replay" : "Live")),
                MutedText(state.Status)
            ]);
        }

        return new Column([.. children]) { Gap = Space.Sm, Padding = Space.Sm };
    }

    private static Node RenderSkillNavItem(CreatorWorkspaceState state, CreatorBehaviorEntry b, bool isSkillsStudio)
    {
        var isSelected = isSkillsStudio
            && string.Equals(state.ActiveBehavior?.ScriptId, b.ScriptId, StringComparison.Ordinal);
        var badge = b.PendingRevision is not null
            ? "Approve"
            : b.IsMounted
                ? (b.MountStatus == BehaviorMountStatus.Faulted
                    ? "Error"
                    : string.Create(CultureInfo.InvariantCulture, $"v{Math.Max(1, b.Version)}"))
                : "Draft";
        var icon = b.PendingRevision is not null || b.MountStatus == BehaviorMountStatus.Faulted
            ? "shield-alert"
            : b.IsSystemSkill
                ? "sparkles"
                : b.IsMounted
                    ? "zap"
                    : "file-code";
        var shortLabel = b.IsSystemSkill && string.Equals(b.DisplayName, b.ScriptId, StringComparison.OrdinalIgnoreCase)
            ? b.ScriptId["ino/".Length..]
            : b.DisplayName;
        var subtitle = b.SubscribedSignals.Length > 0
            ? HumanizeSignalSubtitle(b.SubscribedSignals[0])
            : b.ScriptId;

        return NavItem(
            key: $"behavior:{b.ScriptId}",
            label: shortLabel,
            icon: icon,
            action: $"behavior:{b.ScriptId}",
            selected: isSelected,
            badge: badge,
            command: Sends(new CreatorSelectBehavior(b.ScriptId)),
            subtitle: subtitle);
    }

    internal static string HumanizeSignalSubtitle(string signalAlias)
    {
        if (string.IsNullOrWhiteSpace(signalAlias))
        {
            return "Manual trigger";
        }

        var dot = signalAlias.LastIndexOf('.');
        var tail = dot >= 0 && dot + 1 < signalAlias.Length ? signalAlias[(dot + 1)..] : signalAlias;
        var words = tail.Replace('-', ' ').Replace('_', ' ');
        return $"When {words}";
    }

    private static bool IsInternalOrMountedScriptNode(string label, HashSet<string> mountedScriptIds)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return true;
        }

        var normalized = IScriptCursor.Name(
            label.StartsWith("script/", StringComparison.Ordinal) ? label["script/".Length..] : label);
        var hashIdx = normalized.IndexOf('#', StringComparison.Ordinal);
        if (hashIdx > 0)
        {
            normalized = normalized[..hashIdx];
        }

        if (mountedScriptIds.Contains(label) || mountedScriptIds.Contains(normalized))
        {
            return true;
        }

        return normalized.StartsWith("ino.", StringComparison.Ordinal);
    }

    public static Node CenterPane(
        CreatorWorkspaceState state,
        BrainTopology topology,
        Inspection inspection,
        IReadOnlyList<TraceHop> timelineHops,
        Children? children = null,
        bool? isSkillsStudioOverride = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(timelineHops);

        if (state.ShareSheet.IsOpen)
        {
            return CreatorWorkbenchView.RenderWorkbench(state, children);
        }

        if (state.CanvasMode == "live")
        {
            return RenderLiveStudioPreview(state, inspection, children);
        }

        if (state.CanvasMode == "state" || state.ShowStateGraph)
        {
            return CreatorStateSpaceInspector.HasInspectableUnitOrSynapse(state, inspection)
                ? CreatorStateSpaceInspector.RenderInspectionScene(state, inspection)
                : StateGraphView(CreatorStateSpaceInspector.CreatorGraph);
        }

        if (timelineHops.Count == 0 && CreatorStateSpaceInspector.ShouldProjectLiveSynapseScene(state, inspection))
        {
            return CreatorStateSpaceInspector.RenderInspectionScene(state, inspection);
        }

        var isSkillsStudio = isSkillsStudioOverride ?? (state.Selected is null
            && !state.ShowStateGraph
            && !state.ShowTopologyLens
            && state.CanvasMode == "brain"
            && timelineHops.Count == 0);

        if (isSkillsStudio)
        {
            return CreatorWorkbenchView.RenderWorkbench(state, children);
        }

        var graph = BrainGraph.Build(topology, state.Selected is { Kind: Selection.Node } node ? node.Id : null, key => Sends(new CreatorSelect(key)));
        var replayTraceId = state.TraceId ?? (inspection.Kind == Selection.Pulse ? inspection.Id : "timeline");
        if (timelineHops.Count > 0)
        {
            graph = graph with
            {
                Synapses = [.. graph.Synapses, .. ReplayScript.Synapses(timelineHops, replayTraceId, state.ReplayCursor, topology)],
            };
        }

        // Return BrainSceneNode directly so AppShellNode + NodeRenderer.fills stretches it to 100% window height!
        return graph;
    }

    private static string IconForSynapseForm(CreatorSynapseForm form) => form switch
    {
        CreatorSynapseForm.App => Icons.LayoutGrid,
        CreatorSynapseForm.Flow => "workflow",
        CreatorSynapseForm.Workflow => Icons.Play,
        CreatorSynapseForm.Agent => Icons.Sparkles,
        _ => "cpu",
    };

    private static bool TryResolveLivePreviewTarget(
        CreatorWorkspaceState state,
        Inspection inspection,
        out string embedUri,
        out string embedKind,
        out string? openAppId,
        out string displayTitle)
    {
        embedUri = string.Empty;
        embedKind = "view";
        openAppId = null;
        displayTitle = string.Empty;

        if (state.Selected is not { Kind: Selection.Node, Id: { Length: > 0 } nodeId })
        {
            return false;
        }

        if (AppRef.TryParse(nodeId, out var appRef) && appRef.Name != App)
        {
            embedUri = appRef.ChildKey("view");
            embedKind = "app";
            openAppId = appRef.Name;
            displayTitle = appRef.Name;
            return true;
        }

        if (!nodeId.StartsWith("draft:", StringComparison.Ordinal) && inspection.Alias is { Length: > 0 } unitAlias)
        {
            var slash = nodeId.IndexOf('/', StringComparison.Ordinal);
            if (slash <= 0 || !BrainId.IsValid(nodeId[..slash])) { return false; }
            embedUri = new NeuronId(new BrainId(nodeId[..slash]), "units", $"{unitAlias}/view").ToString();
            embedKind = "unit";
            openAppId = unitAlias;
            displayTitle = unitAlias;
            return true;
        }

        return false;
    }

    private static Node RenderLiveStudioPreview(CreatorWorkspaceState state, Inspection inspection, Children? children)
    {
        if (!TryResolveLivePreviewTarget(state, inspection, out var embedUri, out var embedKind, out var openAppId, out var title))
        {
            return Empty(
                "Select an App or Unit to Preview Live",
                "Pick any installed app or runtime unit in the left sidebar or Brain Graph to mount its live interactive View.");
        }

        double? viewportWidth = state.PreviewViewport switch
        {
            "390" => 390,
            "720" => 720,
            _ => null,
        };

        var viewportBar = HStack(Space.Sm)[
            Button("Back to 3D Graph", "git-branch")
                .Key("preview-back-graph")
                .Small()
                .Sends(new CreatorSelect("mode:brain")),
            children?.TabStrip(ViewportKey, new TabStripProps(
                [new("fill", "Fill"), new("720", "720px"), new("390", "390px")],
                AutomationName: "Preview width",
                SelectedId: state.PreviewViewport)),
            FlexSpacer(),
            openAppId is { Length: > 0 }
                ? new Button("studio-open-window", $"Open {openAppId} ↗", Intent: AppSignals.OpenApp(openAppId))
                {
                    Small = true,
                    Icon = "external-link",
                    Style = OsMixStyles.LinkAction(),
                }
                : null
        ];

        return VStack(Space.Sm)[
            viewportBar,
            StudioFrame($"Live Studio · {title}", $"Mounted via Embed(\"{embedUri}\")", viewportWidth, Embed(embedUri, embedKind))
        ];
    }
}
