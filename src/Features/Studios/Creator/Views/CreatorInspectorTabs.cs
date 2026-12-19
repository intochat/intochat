using System.Globalization;
using DigitalBrain;
using DigitalBrain.UI;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.Host.Visuals;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;
using AppRef = IntoChat.OS.Host.Primitives.AppRef;

namespace IntoChat.OS.Apps.Creator;

internal static class CreatorInspectorTabs
{
    private static readonly HashSet<string> EmptyUnits = [];

    public static IEnumerable<Node> RenderStateTab(CreatorWorkspaceState state, Inspection inspection, IReadOnlyList<TraceHop> timelineHops)
    {
        if (state.Selected is { Kind: Selection.Node })
        {
            yield return RenderSelectedNodeMeta(state, inspection);
        }
        else if (state.Selected is null && timelineHops.Count == 0 && state.ActiveBehavior is { } behavior)
        {
            yield return SettingsSection($"inspector-behavior:{behavior.ScriptId}", "Active Skill",
            [SettingRow($"inspector-behavior-row:{behavior.ScriptId}", behavior.DisplayName, behavior.ScriptId,
                StatusWord(behavior.IsMounted ? StatusKind.Done : StatusKind.Idle, behavior.IsMounted ? "Mounted" : "Draft"), icon: "zap")]);
        }
        else if (state.Selected is null && timelineHops.Count == 0)
        {
            yield return Empty("No Node Selected", "Select any behavior, unit, app, edge, or live signal pulse to inspect its state.");
        }

        var steps = ReplayScript.Steps(timelineHops);
        var cursor = CreatorInspector.Cursor(state, steps.Length);
        var title = cursor is { } at ? string.Create(CultureInfo.InvariantCulture, $"State · Event {at + 1} / {steps.Length}")
            : (inspection.Alias is { Length: > 0 } liveAlias ? $"Live State · {liveAlias}" : "Neuron State");
        yield return JsonTree(title, ReplayScript.StateJsonAt(steps, cursor, inspection.State));
        if (state.ReplayCursor is { } stepIdx && ReplayScript.Diff(steps, stepIdx) is { } diff)
        {
            yield return Table(string.Create(CultureInfo.InvariantCulture, $"State change at step {stepIdx + 1}"), ["Property", "Before", "After"], [.. diff.Select(row => (IReadOnlyList<string>)row)]);
        }
    }

    private static Node RenderSelectedNodeMeta(CreatorWorkspaceState state, Inspection inspection)
    {
        var scriptName = NeuronId.TryParse(state.Selected!.Id, out var selectedNeuron) && BrainGraph.RoleOf(selectedNeuron, EmptyUnits) == BrainGraph.Script
            ? IScriptCursor.ScriptOf(selectedNeuron) : null;
        if (!string.IsNullOrWhiteSpace(scriptName))
        {
            return SettingsSection($"inspector-script:{scriptName}", "Held Script",
            [SettingRow($"inspector-script-id:{scriptName}", scriptName, state.Selected.Id, StatusWord(StatusKind.Done, "Active"),
                Button("Revoke Grants", "shield-off").Key($"inspector-revoke-script:{scriptName}").Small().Sends(new CreatorRevokeScript(scriptName)), icon: "terminal")]);
        }
        if (inspection.Alias is { } alias)
        {
            var ghost = inspection.Id.StartsWith("draft:", StringComparison.Ordinal);
            Node? actions = ghost ? null : HStack(Space.Xs)[
                Button("Preview Live", "eye").Key("preview-unit-live").Small().Sends(new CreatorSelect("mode:live")),
                Button("Share as App-Post", "share-2").Key("share-unit").Small().Sends(new CreatorShare(alias)),
                new Button("open-unit-window", $"Open {alias} ↗", Intent: StudioWindowIntent.OpenApp(alias)) { Small = true, Icon = "external-link", Style = OsMixStyles.LinkAction() }
            ].ToNode();
            return SettingsSection($"inspector-unit:{alias}", "Inspected Unit",
            [SettingRow($"inspector-unit-row:{alias}", alias, inspection.Id, StatusWord(ghost ? StatusKind.Working : StatusKind.Done, ghost ? "Building" : "Deployed"), actions, icon: "cpu")]);
        }
        var isApp = AppRef.TryParse(inspection.Id, out var appRef);
        Node? appActions = isApp ? HStack(Space.Xs)[
            Button($"Preview {appRef.Name}", "eye").Key("preview-compiled-app").Small().Sends(new CreatorSelect("mode:live")),
            new Button("open-app", $"Open {appRef.Name} ↗", Intent: StudioWindowIntent.OpenApp(appRef.Name)) { Small = true, Icon = "external-link", Style = OsMixStyles.LinkAction() }
        ].ToNode() : null;
        return SettingsSection("inspector-node-meta", isApp ? "Compiled App" : "Kernel Neuron",
        [SettingRow("inspector-node-row", isApp ? appRef.Name : inspection.Id, isApp ? inspection.Id : "Kernel address",
            StatusWord(StatusKind.Idle, isApp ? "App" : "Neuron"), appActions, icon: isApp ? Icons.LayoutGrid : "cpu")]);
    }

    public static IEnumerable<Node> RenderSourceTab(CreatorWorkspaceState state, Inspection inspection)
    {
        var orderedFiles = CreatorInspector.OrderedFiles(inspection.FileMap());
        var selectedFile = CreatorInspector.ResolveActiveFile(state.SelectedSourceFile, orderedFiles);
        if (selectedFile is not null)
        {
            var passPct = CreatorStateSpaceInspector.ResolvePassPercent(inspection, state.Transcript);
            var buildBadge = inspection.DeployedUnit?.Hash is { Length: > 0 } hash ? $"build {hash[..Math.Min(8, hash.Length)]}" : (inspection.Synapse?.Form.ToString() ?? "Live Source");
            Node? picker = orderedFiles.Length > 1 ? HStack(Space.Xs, [.. orderedFiles.Select(f =>
                (Node)GhostButton(f).Key($"source-file:{f}").Small().Style(OsMixStyles.FilterPill(string.Equals(f, selectedFile, StringComparison.Ordinal))).Sends(new CreatorSelect($"file:{f}")))]).ToNode() : null;
            yield return SettingsSection("inspector-source-meta", "Source Artifact",
            [SettingRow("inspector-source-file", selectedFile, buildBadge, StatusWord(passPct == 0 ? StatusKind.Error : StatusKind.Done, string.Create(CultureInfo.InvariantCulture, $"{passPct}% pass")), picker, icon: "code")]);
        }
        if (selectedFile is not null && inspection.FileText(selectedFile) is { } content)
        {
            yield return CodeBlock(selectedFile, content, CreatorInspector.InferLanguage(selectedFile));
        }
        else if (state.ActiveBehavior is { } b)
        {
            yield return CodeFeatureBlock(b.FeatureFileName, b.FeatureText, "gherkin", maxHeight: 180);
            yield return CodeFeatureBlock(b.FileName, b.CSharpSource, "csharp", maxHeight: 220);
        }
        else { yield return MutedText("No source files kept for the current selection."); }
    }

    public static IEnumerable<Node> RenderSignalsTab(
        CreatorWorkspaceState state, Inspection inspection, IReadOnlyList<TraceHop> timelineHops, CreatorView.Children? controls)
    {
        if (controls?.Table(CreatorView.InspectorSignalsKey, CreatorInspector.SignalsTableOf(state, inspection, timelineHops)) is { } table) { yield return table; }
        if (inspection.Kind == Selection.Edge) { yield return BuildEdgeSignalsSection(inspection); yield break; }
        if (timelineHops.Count == 0) { yield return MutedText("Select an edge or signal pulse on the graph to inspect its causal signal stream."); yield break; }

        var steps = ReplayScript.Steps(timelineHops);
        if (CreatorInspector.Cursor(state, steps.Length) is { } stepIdx && ReplayScript.Diff(steps, stepIdx) is { } diff)
        {
            yield return Table(string.Create(CultureInfo.InvariantCulture, $"State change at step {stepIdx + 1}"), ["Property", "Before", "After"], [.. diff.Select(row => (IReadOnlyList<string>)row)]);
        }
        var flowIds = timelineHops.Select(static h => h.FlowId).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        if (flowIds.Length > 0)
        {
            yield return SettingsSection("inspector-linked-flows", "Linked Tasks & Flows", [.. flowIds.Select(flowId => (Node)SettingRow(
                $"inspector-flow-row:{flowId}", flowId, "Correlated execution flow",
                new Button($"open-flow:{flowId}", "Open the flow ↗", Intent: StudioWindowIntent.OpenApp("tasks", flowId)) { Small = true, Icon = "tasks", Style = OsMixStyles.LinkAction() }))]);
        }
    }

    private static Node BuildEdgeSignalsSection(Inspection inspection)
    {
        var parts = BrainGraph.ParseEdge(inspection.Id);
        var traceIds = inspection.Signals.Select(static s => s.TraceId).OfType<string>().Distinct(StringComparer.Ordinal).TakeLast(5).ToArray();
        var rows = new List<Node>
        {
            SettingRow("inspector-edge-route", parts is { } p ? $"{p.From} → {p.To}" : inspection.Id,
                inspection.Alias is { Length: > 0 } alias ? $"Signal: {alias}" : "Directed synapse edge", icon: "git-branch"),
        };
        if (traceIds.Length > 0)
        {
            rows.Add(SettingRow("inspector-edge-traces", "Recent Traces", "Open a causal pulse timeline",
                below: HStack(Space.Xs, [.. traceIds.Select(tid => (Node)Button($"Trace {tid}", "activity").Key($"open-trace:{tid}").Small().Sends(new CreatorTrace(tid)))])));
        }
        return SettingsSection("inspector-edge-signals", "Synapse Edge", rows);
    }

    public static IEnumerable<Node> RenderStateGraphTab(CreatorWorkspaceState state, Inspection inspection)
    {
        if (CreatorStateSpaceInspector.HasInspectableUnitOrSynapse(state, inspection))
        {
            var targetAlias = inspection.Alias ?? inspection.Synapse?.Name ?? state.ActiveRunId ?? "behavior";
            yield return CreatorStateSpaceInspector.RenderUnitSummaryCard(targetAlias, inspection.FileMap(), inspection, state.Transcript);
            yield return CreatorStateSpaceInspector.RenderInspectionScene(state, inspection);
            yield break;
        }
        var graph = CreatorStateSpaceInspector.CreatorGraph;
        yield return SettingsSection("inspector-state-space", "State-Space Health",
        [SettingRow("inspector-state-space-summary", "Creator Aggregate",
            string.Create(CultureInfo.InvariantCulture, $"{graph.States.Count} states · {graph.AcceptedTransitions.Count} accepted / {graph.RejectedTransitions.Count} guarded"),
            StatusWord(graph.IsHealthy ? StatusKind.Done : StatusKind.Error, graph.IsHealthy ? "Invariants Healthy" : $"{graph.Violations.Count} Violation(s)"), icon: "git-branch")]);
        yield return StateGraphView(graph);
    }

    public static IEnumerable<Node> RenderScenariosTab(CreatorWorkspaceState state, Inspection inspection)
    {
        var alias = inspection.Alias;
        var caption = alias is { Length: > 0 } ? $"Unit: {alias}" : (state.ActiveBehavior is { } b ? $"Behavior: {b.ScriptId}" : "Select a behavior or unit first.");
        yield return SettingsSection("inspector-scenarios-runner", "Scenario Verification",
        [SettingRow("inspector-scenarios-row", "Deterministic Runner", caption,
            Button("Run scenario", Icons.Play).Key("run-scenario").Small().Guard(state.RequiresSelectedNode).Sends(new CreatorScenario(alias ?? "")), icon: Icons.Play)]);
        if (state.ActiveBehavior is { } activeBehavior && !string.IsNullOrWhiteSpace(activeBehavior.FeatureText))
        {
            yield return CodeFeatureBlock(activeBehavior.FeatureFileName, activeBehavior.FeatureText, "gherkin", maxHeight: 180);
        }
        if (state.Transcript is { Length: > 0 } transcript) { yield return CodeFeatureBlock("Scenario transcript", transcript, "text", maxHeight: 240); }
    }

    public static void RenderApprovalGates(List<Node> children, CreatorWorkspaceState state, Inspection inspection, Approval[] approvals)
    {
        if (approvals.Length == 0) { return; }
        var alias = inspection.Alias;
        var relevant = state.Selected is null ? approvals
            : approvals.Where(a => (alias is not null && a.Subject == alias) || a.Subject == CreatorInspector.App || a.Detail.Contains(CreatorInspector.App, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (relevant.Length == 0) { return; }
        var gateItems = relevant.SelectMany(BuildApprovalGateItem).ToList();
        children.Add(SettingsSection("inspector-approval-gates", "Pending Approval Gates",
        [SettingRow("inspector-approval-status", "Owner Confirmation Required", "Resolve directly in person on this [OwnerSurface]",
            StatusWord(StatusKind.NeedsYou, string.Create(CultureInfo.InvariantCulture, $"{relevant.Length} pending")), VStack(Space.Sm, [.. gateItems]), icon: "shield-alert")]));
    }

    private static IEnumerable<Node> BuildApprovalGateItem(Approval apprv)
    {
        var visual = VisualCatalog.ForApproval(apprv.Subject);
        var rows = new List<ApprovalRowNode> { new("Subject", "", apprv.Subject), new("Kind", "", apprv.Kind.ToString()) };
        if (!string.IsNullOrWhiteSpace(apprv.TraceId)) { rows.Add(new("Trace", "", apprv.TraceId)); }
        yield return ApprovalCard($"gate:{apprv.PlanId}", apprv.PlanId, apprv.Title, apprv.Detail, rows, systemName: "Confirmations", status: "pending", icon: visual.IconKey, capabilityLabel: visual.Label);
        yield return HStack(Space.Sm)[
            Button("Approve & Promote", Icons.Check).Key($"approve:{apprv.PlanId}").Small().Sends(new CreatorApprove(apprv.PlanId)),
            GhostButton("Reject & Abort", "x").Key($"reject:{apprv.PlanId}").Small().Sends(new CreatorReject(apprv.PlanId))
        ];
    }
}
