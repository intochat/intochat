using System.Globalization;
using DigitalBrain;
using DigitalBrain.UI;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.Host.Visuals;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;
using AppRef = IntoChat.OS.Host.Primitives.AppRef;

namespace IntoChat.OS.Apps.Creator;

internal static class CreatorViewCanvas
{
    public static Node TopToolbar(
        CreatorWorkspaceState state,
        IReadOnlyList<TraceHop> timelineHops,
        CreatorView.Children? children,
        bool isSkillsStudio)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(timelineHops);

        var activeLens = isSkillsStudio ? "skills" : (state.ShowStateGraph || state.CanvasMode == "state" ? "state" : "brain");
        var lensSwitcher = children?.TabStrip(CreatorView.GraphModeKey, new TabStripProps(
            [new("skills", "Skills"), new("brain", "Brain"), new("state", "State Graph")],
            AutomationName: "Studio lens",
            SelectedId: activeLens));

        if (isSkillsStudio) { return BuildSkillsToolbar(state, lensSwitcher); }
        return BuildReplayToolbar(state, timelineHops, children, activeLens, lensSwitcher);
    }

    private static Node BuildSkillsToolbar(CreatorWorkspaceState state, Node? lensSwitcher)
    {
        var active = state.ActiveBehavior;
        var behaviorId = active?.ScriptId ?? CreatorBehaviorCatalog.DefaultRouterId;
        var pending = active?.PendingRevision is not null
            || (!string.IsNullOrWhiteSpace(state.PendingMountConsentPlanId) && string.Equals(state.PendingMountConsentScriptId, behaviorId, StringComparison.Ordinal));
        var obs = state.Observatory;
        var statusLabel = pending ? "Needs Approval"
            : obs.LatestEvalPassed && obs.LatestEvalPassAt1 is { } p ? string.Create(CultureInfo.InvariantCulture, $"{p:P0} Pass@1")
            : active is { IsMounted: true } m ? string.Create(CultureInfo.InvariantCulture, $"Active · v{Math.Max(1, m.Version)}") : "Draft";
        var statusKind = pending ? StatusKind.NeedsYou
            : active is { IsMounted: true, MountStatus: BehaviorMountStatus.Faulted } ? StatusKind.Error
            : active is { IsMounted: true } || obs.LatestEvalPassed ? StatusKind.Done : StatusKind.Idle;
        var mountBtn = (pending
            ? PrimaryButton("Approve & Mount", Icons.Check).Key("behavior-approve-skill").Small().Shortcut("⌘M").Sends(new CreatorApproveSkill(behaviorId))
            : PrimaryButton(active is { IsMounted: true } ? "Remount" : "Mount", "zap").Key("behavior-hot-mount").Small().Shortcut("⌘M").Sends(new CreatorHotMountBehavior(behaviorId, active?.ExperienceId))).ToNode();

        return HStack(Space.Sm)[
            lensSwitcher, StatusWord(statusKind, statusLabel),
            GhostButton(state.ShowTelemetryDrawer ? "Hide Telemetry" : "Telemetry", "activity").Key("creator:obs:toggle").Small().Sends(new CreatorToggleTelemetryDrawer(!state.ShowTelemetryDrawer)),
            FlexSpacer(),
            OverflowSafeActionRow([
                SoftButton("Run", Icons.Play).Key("behavior-run-scenarios").Small().Shortcut("⌘↵").Sends(new CreatorRunScenarios(behaviorId)).ToNode(),
                mountBtn,
                GhostButton("Publish", "package").Key("behavior-share-experience").Small().Shortcut("⌘⇧P").Sends(new CreatorOpenShareExperienceSheet(active?.ExperienceId)).ToNode(),
                LinkButton("Marketplace ↗", "store").Key("open-marketplace-studio").Small().WithIntent(IntentKind.OpenWindow, StudioWindowIntent.OpenApp("marketplace", "experiences").Arg).ToNode(),
                LinkButton("Ask @ino ↗", Icons.Sparkles).Key("ask-ino-skill").Small().WithIntent(IntentKind.OpenWindow, StudioWindowIntent.OpenApp("ino").Arg).ToNode(),
            ], maxVisible: 3, overflowLabel: "More", automationName: "Creator studio actions")
        ];
    }

    private static Node BuildReplayToolbar(
        CreatorWorkspaceState state, IReadOnlyList<TraceHop> timelineHops, CreatorView.Children? children, string activeLens, Node? lensSwitcher)
    {
        var steps = ReplayScript.Steps(timelineHops);
        var hasEvents = steps.Length > 0;
        var readout = ReplayScript.FormatCursorReadout(state.ReplayCursor, steps.Length);
        var activeContext = state.Selected switch
        {
            { Kind: Selection.Pulse, Id: { Length: > 0 } pid } => StatusWord(state.IsReplayActive ? StatusKind.Working : StatusKind.Done, $"Trace · {pid}"),
            { Kind: Selection.Edge } => StatusWord(StatusKind.Idle, "Signal Edge"),
            { Kind: Selection.Node, Id: { Length: > 0 } nid } => StatusWord(StatusKind.Done, BrainGraph.AliasOf(nid) ?? nid),
            _ => StatusWord(activeLens == "state" ? StatusKind.Done : StatusKind.Idle, activeLens == "state" ? "State Space" : "Live Topology"),
        };
        Node[] items = [
            lensSwitcher ?? new Spacer(0), activeContext, FlexSpacer(),
            Button("First", "chevrons-left").Key("replay-first").Small().Disabled(!hasEvents).Sends(new CreatorReplay("first")),
            Button("Prev", "chevron-left").Key("replay-prev").Small().Disabled(!hasEvents).Sends(new CreatorReplay("prev")),
            PrimaryButton(state.IsReplayActive ? "Live" : "Replay", state.IsReplayActive ? "play" : "pause").Key("replay-toggle").Small().Disabled(!hasEvents && !state.IsReplayActive).Sends(new CreatorReplay("toggle")),
            Button("Next", "chevron-right").Key("replay-next").Small().Disabled(!hasEvents).Sends(new CreatorReplay("next")),
            Button("Last", "chevrons-right").Key("replay-last").Small().Disabled(!hasEvents).Sends(new CreatorReplay("last")),
            GhostButton("Stop", "radio").Key("replay-live").Small().Disabled(!state.IsReplayActive).Sends(new CreatorReplay("stop")),
            children?.Slider(CreatorView.ReplaySliderKey, ReplaySliderOf(state, steps.Length)) ?? new Spacer(0),
            StatusWord(state.IsReplayActive ? StatusKind.Working : StatusKind.Idle, readout),
            GhostButton(readout, "history").Key("replay-cursor-readout").Small().Sends(new CreatorReplay("toggle")),
            LinkButton("Open Tasks ↗", Icons.Sparkles).Key("open-tasks-studio").Small().WithIntent(IntentKind.OpenWindow, StudioWindowIntent.OpenApp("tasks", state.ActiveRunId).Arg).ToButton(),
        ];
        double[] extents = [0, 0, 0, 0, 0, 0, 0, 0, 0, 144, 0, 0, 0];
        var brainRow = new Row(items) { Gap = Space.Sm, Extents = extents };
        return state.ShowTelemetryDrawer ? VStack(Space.Xs, brainRow, TelemetryDrawer(state, state.ActiveBehavior?.ScriptId, state.ActiveBehavior?.ExperienceId)) : brainRow;
    }

    public static Node TelemetryDrawer(CreatorWorkspaceState state, string? scriptId, string? experienceId)
    {
        var obs = state.Observatory;
        var targetSkillId = !string.IsNullOrWhiteSpace(experienceId) ? experienceId : (!string.IsNullOrWhiteSpace(scriptId) ? scriptId : obs.LatestEvalSkillId);
        var evalLabel = obs.LatestEvalSkillId is { Length: > 0 } && obs.LatestEvalPassAt1 is { } passAt1
            ? string.Create(CultureInfo.InvariantCulture, $"Eval · {obs.LatestEvalSkillId} {passAt1:P0} Pass@1 (ECE {obs.LatestEvalEce ?? 0.0:0.000}, S1 {obs.LatestEvalOffloadRatio ?? 0.0:P0})")
            : "Eval · Ready to verify";
        var giLabel = string.Create(CultureInfo.InvariantCulture, $"GI · S1 {obs.System1OffloadPercent:0.#}% · D_B {obs.FractalDimension:0.##} · {obs.PromotedRuleCount} rules · {obs.KnotCount} knots");
        return Surface(SurfaceKind.Elevated, padding: 12)[
            VStack(Space.Xs)[
                HStack(Space.Sm)[
                    MutedText(giLabel), MutedText("·"), MutedText(evalLabel),
                    obs.ExportedBundleStatus is { Length: > 0 } exportStatus ? StatusWord(StatusKind.Done, exportStatus) : null,
                    FlexSpacer(),
                    GhostButton("Refresh Telemetry", Icons.Sparkles).Key("creator:obs:refresh").Small().Sends(new CreatorRefreshObservatory()),
                    SoftButton("Export .intochatskill", "package").Key("creator:obs:pack-skill").Small().Sends(new CreatorPackSkill(targetSkillId, PublishToMarketplace: true)),
                    GhostButton("Hide", "x").Key("creator:obs:close").Small().Sends(new CreatorToggleTelemetryDrawer(false))
                ]
            ]
        ];
    }

    public static SliderProps ReplaySliderOf(CreatorWorkspaceState state, int stepCount)
    {
        ArgumentNullException.ThrowIfNull(state);
        var cursor = state.ReplayCursor is { } c && stepCount > 0 ? Math.Clamp(c, 0, stepCount - 1) : (long?)null;
        return new SliderProps(
            ReplayScript.FormatCursorReadout(cursor, stepCount),
            Min: stepCount >= 2 ? 1d : 0d, Max: stepCount >= 2 ? stepCount : 1d, Step: 1,
            IsEnabled: stepCount > 0, AutomationName: "Replay timeline", Value: stepCount == 0 ? 0d : cursor is { } at ? at + 1d : stepCount);
    }

    public static Node CenterPane(
        CreatorWorkspaceState state, BrainTopology topology, Inspection inspection,
        IReadOnlyList<TraceHop> timelineHops, CreatorView.Children? children, bool? isSkillsStudioOverride)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(timelineHops);

        if (state.ShareSheet.IsOpen) { return CreatorWorkbenchView.RenderWorkbench(state, children); }
        if (state.CanvasMode == "live") { return RenderLiveStudioPreview(state, inspection, children); }
        if (state.CanvasMode == "state" || state.ShowStateGraph)
        {
            return CreatorStateSpaceInspector.HasInspectableUnitOrSynapse(state, inspection)
                ? CreatorStateSpaceInspector.RenderInspectionScene(state, inspection) : StateGraphView(CreatorStateSpaceInspector.CreatorGraph);
        }
        if (timelineHops.Count == 0 && CreatorStateSpaceInspector.ShouldProjectLiveSynapseScene(state, inspection))
        {
            return CreatorStateSpaceInspector.RenderInspectionScene(state, inspection);
        }
        if (isSkillsStudioOverride ?? CreatorView.IsSkillsStudioView(state, timelineHops)) { return CreatorWorkbenchView.RenderWorkbench(state, children); }
        var graph = BrainGraph.Build(topology, state.Selected is { Kind: Selection.Node } node ? node.Id : null, key => Sends(new CreatorSelect(key)));
        var replayTraceId = state.TraceId ?? (inspection.Kind == Selection.Pulse ? inspection.Id : "timeline");
        return timelineHops.Count > 0 ? graph with { Synapses = [.. graph.Synapses, .. ReplayScript.Synapses(timelineHops, replayTraceId, state.ReplayCursor, topology)] } : graph;
    }

    public static string IconForSynapseForm(CreatorSynapseForm form) => form switch
    {
        CreatorSynapseForm.App => Icons.LayoutGrid,
        CreatorSynapseForm.Flow => "workflow",
        CreatorSynapseForm.Workflow => Icons.Play,
        CreatorSynapseForm.Agent => Icons.Sparkles,
        _ => "cpu",
    };

    private static Node RenderLiveStudioPreview(CreatorWorkspaceState state, Inspection inspection, CreatorView.Children? children)
    {
        if (!TryResolveLivePreviewTarget(state, inspection, out var embedUri, out var embedKind, out var openAppId, out var title))
        {
            return Empty("Select an App or Unit to Preview Live", "Pick any installed app or runtime unit in the left sidebar or Brain Graph to mount its live interactive View.");
        }
        double? viewportWidth = state.PreviewViewport switch { "390" => 390, "720" => 720, _ => null };
        var bar = HStack(Space.Sm)[
            Button("Back to 3D Graph", "git-branch").Key("preview-back-graph").Small().Sends(new CreatorSelect("mode:brain")),
            children?.TabStrip(CreatorView.ViewportKey, new TabStripProps([new("fill", "Fill"), new("720", "720px"), new("390", "390px")], AutomationName: "Preview width", SelectedId: state.PreviewViewport)),
            FlexSpacer(),
            openAppId is { Length: > 0 } ? new Button("studio-open-window", $"Open {openAppId} ↗", Intent: StudioWindowIntent.OpenApp(openAppId)) { Small = true, Icon = "external-link", Style = OsMixStyles.LinkAction() } : null
        ];
        return VStack(Space.Sm)[bar, StudioFrame($"Live Studio · {title}", $"Mounted via Embed(\"{embedUri}\")", viewportWidth, Embed(embedUri, embedKind))];
    }

    private static bool TryResolveLivePreviewTarget(
        CreatorWorkspaceState state, Inspection inspection, out string embedUri, out string embedKind, out string? openAppId, out string displayTitle)
    {
        embedUri = string.Empty; embedKind = "view"; openAppId = null; displayTitle = string.Empty;
        if (state.Selected is not { Kind: Selection.Node, Id: { Length: > 0 } nodeId }) { return false; }
        if (AppRef.TryParse(nodeId, out var appRef) && appRef.Name != CreatorView.App)
        {
            embedUri = appRef.ChildKey("view"); embedKind = "app"; openAppId = appRef.Name; displayTitle = appRef.Name; return true;
        }
        if (!nodeId.StartsWith("draft:", StringComparison.Ordinal) && inspection.Alias is { Length: > 0 } unitAlias)
        {
            var slash = nodeId.IndexOf('/', StringComparison.Ordinal);
            if (slash <= 0 || !BrainId.IsValid(nodeId[..slash])) { return false; }
            embedUri = new NeuronId(new BrainId(nodeId[..slash]), "units", $"{unitAlias}/view").ToString();
            embedKind = "unit"; openAppId = unitAlias; displayTitle = unitAlias; return true;
        }
        return false;
    }
}
