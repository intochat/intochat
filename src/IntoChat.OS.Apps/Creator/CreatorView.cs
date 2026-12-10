using DigitalBrain;
using DigitalBrain.UI;
using IntoChat.OS.Host.Primitives;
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

    // Child keys of Creator's control.tabStrip selectors: the graph mode in the toolbar, the skill studio tab strip, and the live preview's viewport width.
    public const string GraphModeKey = "creator-graph-mode";
    public const string ViewportKey = "creator-viewport";
    public const string SkillTabsKey = "creator-skill-tabs";

    // Child keys of the time-travel slider (control.slider), the inspector's tab strip (control.tabStrip) and its signals table
    // (control.queryTable). Creator owns the cursor, the tab and the rows; each child only signals the person's change.
    public const string ReplaySliderKey = "creator-replay";
    public const string InspectorTabsKey = "creator-inspector-tabs";
    public const string InspectorSignalsKey = "creator-signals";

    // What the Creator view needs from its screen to draw a control child: only the screen can render one. A view drawn without the
    // screen (a static render) has no children and leaves them out.
    public sealed record Children(
        Func<string, TabStripProps, Node> TabStrip,
        Func<string, SliderProps, Node> Slider,
        Func<string, QueryTableProps, Node> Table);

    public static View Render(
        CreatorWorkspaceState state,
        BrainTopology topology,
        Approval[] approvals,
        Inspection inspection,
        IReadOnlyList<TraceHop>? timelineHops = null,
        CreatorSynapseDefinition[]? synapses = null,
        string transition = "",
        DigitalBrain.Units.DeployedSource[]? deployedUnits = null,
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
        DigitalBrain.Units.DeployedSource[]? deployedUnits = null,
        Children? children = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(timelineHops);

        var isSkillsStudio = state.Selected is null
            && !state.ShowStateGraph
            && state.CanvasMode == "brain"
            && timelineHops.Count == 0;

        var toolbar = TopToolbar(state, timelineHops, children, isSkillsStudio);
        var left = LeftPane(state, topology, approvals, synapses, deployedUnits, isSkillsStudio);
        var center = CenterPane(state, topology, inspection, timelineHops, children);
        var right = isSkillsStudio && approvals.Length == 0
            ? null
            : CreatorInspector.Render(state, inspection, timelineHops, approvals, children);

        return AppShell(
            key: "creator-shell",
            sidebar: left,
            body: center,
            toolbar: toolbar,
            inspector: right,
            automationName: "Creator Skills & Brain Studio",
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

        var activeGraphMode = state.ShowStateGraph || state.CanvasMode == "state" ? "state" : "brain";
        var modeSwitcher = children?.TabStrip(GraphModeKey, new TabStripProps(
            [new("brain", "Skills & Brain"), new("state", "State Graph")],
            AutomationName: "Studio mode",
            SelectedId: activeGraphMode));

        if (isSkillsStudio)
        {
            var activeBehavior = state.ActiveBehavior;
            var behaviorId = activeBehavior?.ScriptId ?? CreatorBehaviorCatalog.DefaultRouterId;
            var hasPendingConsent = activeBehavior?.PendingRevision is not null
                || (!string.IsNullOrWhiteSpace(state.PendingMountConsentPlanId)
                    && string.Equals(state.PendingMountConsentScriptId, behaviorId, StringComparison.Ordinal));
            var mountedBadge = hasPendingConsent
                ? StatusPill(StatusKind.NeedsYou, "Needs Consent")
                : activeBehavior is { IsMounted: true } mounted
                    ? StatusPill(
                        mounted.MountStatus == BehaviorMountStatus.Faulted ? StatusKind.Error : StatusKind.Done,
                        $"v{Math.Max(1, mounted.Version)} · Mounted")
                    : StatusPill(StatusKind.Idle, activeBehavior?.Origin ?? "draft");

            var studioItems = new List<Node>
            {
                modeSwitcher ?? new Spacer(0),
                mountedBadge,
                FlexSpacer(),
                Button("Verify Scenarios", Icons.Play)
                    .Key("behavior-run-scenarios")
                    .Small()
                    .Sends(new CreatorRunScenarios(behaviorId)),
                hasPendingConsent
                    ? PrimaryButton("Approve & Mount", Icons.Check)
                        .Key("behavior-approve-skill")
                        .Small()
                        .Sends(new CreatorApproveSkill(behaviorId))
                    : PrimaryButton("Save & Hot-Mount", "zap")
                        .Key("behavior-hot-mount")
                        .Small()
                        .Sends(new CreatorHotMountBehavior(behaviorId, activeBehavior?.ExperienceId)),
                GhostButton("Share Package", "share-2")
                    .Key("behavior-share-experience")
                    .Small()
                    .Sends(new CreatorOpenShareExperienceSheet(activeBehavior?.ExperienceId)),
                new Button("ask-ino-skill", "Ask @ino ↗", Intent: AppSignals.OpenApp("ino"))
                {
                    Small = true,
                    Icon = Icons.Sparkles,
                    Style = OsMixStyles.LinkAction(),
                },
            };

            return HStack(Space.Xs, [.. studioItems]);
        }

        var steps = ReplayScript.Steps(timelineHops);
        var hasEvents = steps.Length > 0;
        var cursorReadout = ReplayScript.FormatCursorReadout(state.ReplayCursor, steps.Length);
        var toggleLabel = state.IsReplayActive ? "Live" : "Replay";
        var toggleIcon = state.IsReplayActive ? "play" : "pause";

        Node[] items =
        [
            // A zero spacer keeps the slider's extent index when the view is drawn without the screen.
            modeSwitcher ?? new Spacer(0),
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
            GhostButton(cursorReadout, "history")
                .Key("replay-cursor-readout")
                .Small()
                .Sends(new CreatorReplay("toggle")),
            // A zero spacer keeps the extents' indexes when the view is drawn without the screen.
            children?.Slider(ReplaySliderKey, ReplaySliderOf(state, steps.Length)) ?? new Spacer(0),
            new Button("open-tasks-studio", "Open Tasks ↗", Intent: AppSignals.OpenApp("tasks", state.ActiveRunId))
            {
                Small = true,
                Icon = Icons.Sparkles,
                Style = OsMixStyles.LinkAction(),
            },
        ];

        // Extent index 8 gives the replay slider child a compact 144px inline width inside the single <=44px row.
        double[] extents = [0, 0, 0, 0, 0, 0, 0, 0, 144, 0];
        return new Row(items) { Gap = Space.Xs, Extents = extents };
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
        DigitalBrain.Units.DeployedSource[]? deployedUnits = null,
        bool isSkillsStudio = false)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(approvals);

        var children = new List<Node>();

        // 0. Reactive Skills (ISkill + IBehaviorHost), grouped cleanly by Needs Attention, Custom Skills, and System (@ino).
        var behaviors = (state.Behaviors.Length > 0 ? state.Behaviors : CreatorBehaviorCatalog.BuiltInBehaviors())
            .DistinctBy(static b => b.ScriptId, StringComparer.Ordinal)
            .Take(24)
            .ToArray();

        children.Add(HStack(Space.Xs)[
            SectionHeader("Skills"),
            FlexSpacer(),
            Button("New", Icons.Plus)
                .Key("behavior-new")
                .Small()
                .Sends(new CreatorNewBehavior())
        ]);

        var attentionSkills = behaviors.Where(static b => b.NeedsAttention).ToArray();
        var customSkills = behaviors.Where(static b => !b.NeedsAttention && !b.IsSystemSkill).ToArray();
        var systemSkills = behaviors.Where(static b => !b.NeedsAttention && b.IsSystemSkill).ToArray();

        if (attentionSkills.Length > 0)
        {
            children.Add(SectionHeader("Needs Attention"));
            foreach (var b in attentionSkills)
            {
                children.Add(RenderSkillNavItem(state, b, isSkillsStudio));
            }
        }

        if (customSkills.Length > 0)
        {
            children.Add(SectionHeader("Custom Skills"));
            foreach (var b in customSkills)
            {
                children.Add(RenderSkillNavItem(state, b, isSkillsStudio));
            }
        }

        if (systemSkills.Length > 0)
        {
            children.Add(SectionHeader("System (@ino)"));
            foreach (var b in systemSkills)
            {
                children.Add(RenderSkillNavItem(state, b, isSkillsStudio));
            }
        }

        // Only include non-duplicate Brain Topology targets when present (never render Installed Apps launcher duplicates
        // or scary inline [Revoke] buttons on every mounted script row).
        var mountedScriptIds = new HashSet<string>(behaviors.Select(static b => b.ScriptId), StringComparer.Ordinal);
        var scriptNodes = topology.Nodes
            .Where(n => n.Role == BrainGraph.Script && !mountedScriptIds.Contains(n.Label))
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
                    command: Sends(new CreatorSelect(BrainGraph.NodeKey(script.Id)))));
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
                    command: Sends(new CreatorSelect(BrainGraph.NodeKey(node.Id)))));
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
                    ?? (synapse.Runs > 0 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{synapse.Runs}x") : null);
                children.Add(NavItem(
                    key: $"synapse:{synapse.Id}",
                    label: $"{synapse.Name} · {synapse.Form}",
                    icon: IconForSynapseForm(synapse.Form),
                    action: synTarget,
                    selected: isSelectedSynapse,
                    badge: badge,
                    command: Sends(new CreatorSelect(synTarget))));
            }
        }

        if (approvals.Length > 0 || !string.IsNullOrWhiteSpace(state.Status))
        {
            children.Add(HStack(Space.Xs)[
                StatusPill(
                    approvals.Length > 0 ? StatusKind.NeedsYou : (state.IsReplayActive ? StatusKind.Working : StatusKind.Idle),
                    approvals.Length > 0 ? $"{approvals.Length} Approval(s)" : (state.IsReplayActive ? "Replay" : "Live")),
                MutedText(state.Status)
            ]);
        }

        return VStack(Space.Xs, [.. children]);
    }

    private static Node RenderSkillNavItem(CreatorWorkspaceState state, CreatorBehaviorEntry b, bool isSkillsStudio)
    {
        var isSelected = isSkillsStudio
            && string.Equals(state.ActiveBehavior?.ScriptId, b.ScriptId, StringComparison.Ordinal);
        var badge = b.PendingRevision is not null
            ? "Consent"
            : b.IsMounted
                ? (b.MountStatus == BehaviorMountStatus.Faulted ? "Faulted" : $"v{Math.Max(1, b.Version)}")
                : b.Origin;
        var icon = b.PendingRevision is not null
            ? Icons.Hand
            : b.MountStatus == BehaviorMountStatus.Faulted
                ? Icons.TriangleAlert
                : b.IsMounted
                    ? "zap"
                    : "file-code";
        return NavItem(
            key: $"behavior:{b.ScriptId}",
            label: b.DisplayName,
            icon: icon,
            action: $"behavior:{b.ScriptId}",
            selected: isSelected,
            badge: badge,
            command: Sends(new CreatorSelectBehavior(b.ScriptId)));
    }

    public static Node CenterPane(
        CreatorWorkspaceState state,
        BrainTopology topology,
        Inspection inspection,
        IReadOnlyList<TraceHop> timelineHops,
        Children? children = null)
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

        if (state.Selected is null && timelineHops.Count == 0)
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

        var viewportBar = HStack(Space.Xs)[
            Button("Back to 3D Graph", "git-branch")
                .Key("preview-back-graph")
                .Small()
                .Sends(new CreatorSelect("mode:brain")),
            children?.TabStrip(ViewportKey, new TabStripProps(
                [new("fill", "Fill"), new("720", "720px"), new("390", "390px")],
                AutomationName: "Preview width",
                SelectedId: state.PreviewViewport)),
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
