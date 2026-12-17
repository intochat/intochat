using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Host.Visuals;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Creator;

public static class CreatorInspector
{
    private const string App = CreatorView.App;
    private static readonly HashSet<string> EmptyUnits = [];

    public static Node Render(
        CreatorWorkspaceState state,
        Inspection inspection,
        IReadOnlyList<TraceHop> timelineHops,
        Approval[] approvals,
        CreatorView.Children? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(timelineHops);
        ArgumentNullException.ThrowIfNull(approvals);

        List<Node> children =
        [
            HStack(Space.Sm)[
                SectionHeader("Inspector"),
                FlexSpacer(),
                GhostButton("Clear selection", "x")
                    .Key("clear-selection")
                    .Small()
                    .Sends(new CreatorSelect())
            ],
        ];

        if (controls?.TabStrip(CreatorView.InspectorTabsKey, InspectorTabsOf(state)) is { } tabs)
        {
            children.Add(tabs);
        }

        if (inspection.Notice is { Length: > 0 } notice)
        {
            children.Add(Banner("Note", notice));
        }

        children.AddRange(state.InspectorTab switch
        {
            "source" => RenderSourceTab(state, inspection),
            "signals" => RenderSignalsTab(state, inspection, timelineHops, controls),
            "state-graph" => RenderStateGraphTab(state, inspection),
            "scenarios" => RenderScenariosTab(state, inspection),
            _ => RenderStateTab(state, inspection, timelineHops),
        });

        RenderApprovalGates(children, state, inspection, approvals);

        return VStack(Space.Sm, [.. children]);
    }

    private static IEnumerable<Node> RenderStateTab(
        CreatorWorkspaceState state,
        Inspection inspection,
        IReadOnlyList<TraceHop> timelineHops)
    {
        if (state.Selected is { Kind: Selection.Node })
        {
            var scriptName = DigitalBrain.NeuronId.TryParse(state.Selected.Id, out var selectedNeuron)
                && BrainGraph.RoleOf(selectedNeuron, EmptyUnits) == BrainGraph.Script
                    ? IntoChat.OS.Modules.Apps.Scripts.IScriptCursor.ScriptOf(selectedNeuron)
                    : null;
            if (!string.IsNullOrWhiteSpace(scriptName))
            {
                yield return SettingsSection(
                    $"inspector-script:{scriptName}",
                    "Held Script",
                    [
                        SettingRow(
                            $"inspector-script-id:{scriptName}",
                            scriptName,
                            state.Selected.Id,
                            control: StatusWord(StatusKind.Done, "Active"),
                            below: Button("Revoke Grants", "shield-off")
                                .Key($"inspector-revoke-script:{scriptName}")
                                .Small()
                                .Sends(new CreatorRevokeScript(scriptName)),
                            icon: "terminal"),
                    ]);
            }
            else if (inspection.Alias is { } alias)
            {
                var ghost = inspection.Id.StartsWith("draft:", StringComparison.Ordinal);
                Node? unitActions = ghost
                    ? null
                    : HStack(Space.Xs)[
                        Button("Preview Live", "eye")
                            .Key("preview-unit-live")
                            .Small()
                            .Sends(new CreatorSelect("mode:live")),
                        Button("Share as App-Post", "share-2")
                            .Key("share-unit")
                            .Small()
                            .Sends(new CreatorShare(alias)),
                        new Button("open-unit-window", $"Open {alias} ↗", Intent: AppSignals.OpenApp(alias))
                        {
                            Small = true,
                            Icon = "external-link",
                            Style = OsMixStyles.LinkAction(),
                        }
                    ].ToNode();

                yield return SettingsSection(
                    $"inspector-unit:{alias}",
                    "Inspected Unit",
                    [
                        SettingRow(
                            $"inspector-unit-row:{alias}",
                            alias,
                            inspection.Id,
                            control: StatusWord(ghost ? StatusKind.Working : StatusKind.Done, ghost ? "Building" : "Deployed"),
                            below: unitActions,
                            icon: "cpu"),
                    ]);
            }
            else
            {
                var isApp = IntoChat.OS.Host.Primitives.AppRef.TryParse(inspection.Id, out var appRef);
                Node? appActions = isApp
                    ? HStack(Space.Xs)[
                        Button($"Preview {appRef.Name}", "eye")
                            .Key("preview-compiled-app")
                            .Small()
                            .Sends(new CreatorSelect("mode:live")),
                        new Button("open-app", $"Open {appRef.Name} ↗", Intent: AppSignals.OpenApp(appRef.Name))
                        {
                            Small = true,
                            Icon = "external-link",
                            Style = OsMixStyles.LinkAction(),
                        }
                    ].ToNode()
                    : null;

                yield return SettingsSection(
                    "inspector-node-meta",
                    isApp ? "Compiled App" : "Kernel Neuron",
                    [
                        SettingRow(
                            "inspector-node-row",
                            isApp ? appRef.Name : inspection.Id,
                            isApp ? inspection.Id : "Kernel address",
                            control: StatusWord(StatusKind.Idle, isApp ? "App" : "Neuron"),
                            below: appActions,
                            icon: isApp ? Icons.LayoutGrid : "cpu"),
                    ]);
            }
        }
        else if (state.Selected is null && timelineHops.Count == 0 && state.ActiveBehavior is { } behavior)
        {
            yield return SettingsSection(
                $"inspector-behavior:{behavior.ScriptId}",
                "Active Skill",
                [
                    SettingRow(
                        $"inspector-behavior-row:{behavior.ScriptId}",
                        behavior.DisplayName,
                        behavior.ScriptId,
                        control: StatusWord(
                            behavior.IsMounted ? StatusKind.Done : StatusKind.Idle,
                            behavior.IsMounted ? "Mounted" : "Draft"),
                        icon: "zap"),
                ]);
        }
        else if (state.Selected is null && timelineHops.Count == 0)
        {
            yield return Empty(
                "No Node Selected",
                "Select any behavior, unit, app, edge, or live signal pulse to inspect its state.");
        }

        var steps = ReplayScript.Steps(timelineHops);
        var cursor = Cursor(state, steps.Length);
        var title = cursor is { } at
            ? string.Create(CultureInfo.InvariantCulture, $"State · Event {at + 1} / {steps.Length}")
            : (inspection.Alias is { Length: > 0 } liveAlias ? $"Live State · {liveAlias}" : "Neuron State");
        yield return JsonTree(title, ReplayScript.StateJsonAt(steps, cursor, inspection.State));

        if (state.ReplayCursor is { } stepIdx && ReplayScript.Diff(steps, stepIdx) is { } diff)
        {
            yield return Table(
                string.Create(CultureInfo.InvariantCulture, $"State change at step {stepIdx + 1}"),
                ["Property", "Before", "After"],
                [.. diff.Select(row => (IReadOnlyList<string>)row)]);
        }
    }

    private static IEnumerable<Node> RenderSourceTab(CreatorWorkspaceState state, Inspection inspection)
    {
        var orderedFiles = OrderedFiles(inspection.FileMap());
        var selectedFile = ResolveActiveFile(state.SelectedSourceFile, orderedFiles);
        if (selectedFile is not null)
        {
            var passPct = CreatorStateSpaceInspector.ResolvePassPercent(inspection, state.Transcript);
            var buildBadge = inspection.DeployedUnit?.Hash is { Length: > 0 } hash
                ? $"build {hash[..Math.Min(8, hash.Length)]}"
                : (inspection.Synapse?.Form.ToString() ?? "Live Source");

            Node? filePicker = orderedFiles.Length > 1
                ? HStack(Space.Xs, [.. orderedFiles.Select(file =>
                {
                    var isSelected = string.Equals(file, selectedFile, StringComparison.Ordinal);
                    return (Node)GhostButton(file)
                        .Key($"source-file:{file}")
                        .Small()
                        .Style(OsMixStyles.FilterPill(isSelected))
                        .Sends(new CreatorSelect($"file:{file}"));
                })]).ToNode()
                : null;

            yield return SettingsSection(
                "inspector-source-meta",
                "Source Artifact",
                [
                    SettingRow(
                        "inspector-source-file",
                        selectedFile,
                        buildBadge,
                        control: StatusWord(
                            passPct == 0 ? StatusKind.Error : StatusKind.Done,
                            string.Create(CultureInfo.InvariantCulture, $"{passPct}% pass")),
                        below: filePicker,
                        icon: "code"),
                ]);
        }

        if (selectedFile is not null && inspection.FileText(selectedFile) is { } content)
        {
            yield return CodeBlock(selectedFile, content, InferLanguage(selectedFile));
        }
        else if (state.ActiveBehavior is { } behavior)
        {
            yield return CodeFeatureBlock(behavior.FeatureFileName, behavior.FeatureText, "gherkin", maxHeight: 180);
            yield return CodeFeatureBlock(behavior.FileName, behavior.CSharpSource, "csharp", maxHeight: 220);
        }
        else
        {
            yield return MutedText("No source files kept for the current selection.");
        }
    }

    private static IEnumerable<Node> RenderSignalsTab(
        CreatorWorkspaceState state,
        Inspection inspection,
        IReadOnlyList<TraceHop> timelineHops,
        CreatorView.Children? controls)
    {
        if (controls?.Table(CreatorView.InspectorSignalsKey, SignalsTableOf(state, inspection, timelineHops)) is { } table)
        {
            yield return table;
        }

        if (inspection.Kind == Selection.Edge)
        {
            var parts = BrainGraph.ParseEdge(inspection.Id);
            var traceIds = inspection.Signals
                .Select(static s => s.TraceId)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .TakeLast(5)
                .ToArray();

            var rows = new List<Node>
            {
                SettingRow(
                    "inspector-edge-route",
                    parts is { } p ? $"{p.From} → {p.To}" : inspection.Id,
                    inspection.Alias is { Length: > 0 } alias ? $"Signal: {alias}" : "Directed synapse edge",
                    icon: "git-branch"),
            };

            if (traceIds.Length > 0)
            {
                rows.Add(SettingRow(
                    "inspector-edge-traces",
                    "Recent Traces",
                    "Open a causal pulse timeline",
                    below: HStack(Space.Xs, [.. traceIds.Select(traceId =>
                        (Node)Button($"Trace {traceId}", "activity")
                            .Key($"open-trace:{traceId}")
                            .Small()
                            .Sends(new CreatorTrace(traceId)))])));
            }

            yield return SettingsSection("inspector-edge-signals", "Synapse Edge", rows);
            yield break;
        }

        if (timelineHops.Count == 0)
        {
            yield return MutedText("Select an edge or signal pulse on the graph to inspect its causal signal stream.");
            yield break;
        }

        var steps = ReplayScript.Steps(timelineHops);
        if (Cursor(state, steps.Length) is { } stepIdx && ReplayScript.Diff(steps, stepIdx) is { } diff)
        {
            yield return Table(
                string.Create(CultureInfo.InvariantCulture, $"State change at step {stepIdx + 1}"),
                ["Property", "Before", "After"],
                [.. diff.Select(row => (IReadOnlyList<string>)row)]);
        }

        var flowIds = timelineHops.Select(static h => h.FlowId).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        if (flowIds.Length > 0)
        {
            yield return SettingsSection(
                "inspector-linked-flows",
                "Linked Tasks & Flows",
                [
                    .. flowIds.Select(flowId => (Node)SettingRow(
                        $"inspector-flow-row:{flowId}",
                        flowId,
                        "Correlated execution flow",
                        control: new Button($"open-flow:{flowId}", "Open the flow ↗", Intent: AppSignals.OpenApp("tasks", flowId))
                        {
                            Small = true,
                            Icon = "tasks",
                            Style = OsMixStyles.LinkAction(),
                        }))
                ]);
        }
    }

    private static IEnumerable<Node> RenderStateGraphTab(CreatorWorkspaceState state, Inspection inspection)
    {
        if (CreatorStateSpaceInspector.HasInspectableUnitOrSynapse(state, inspection))
        {
            var targetAlias = inspection.Alias ?? inspection.Synapse?.Name ?? state.ActiveRunId ?? "behavior";
            yield return CreatorStateSpaceInspector.RenderUnitSummaryCard(targetAlias, inspection.FileMap(), inspection, state.Transcript);
            yield return CreatorStateSpaceInspector.RenderInspectionScene(state, inspection);
            yield break;
        }

        var creatorGraph = CreatorStateSpaceInspector.CreatorGraph;
        yield return SettingsSection(
            "inspector-state-space",
            "State-Space Health",
            [
                SettingRow(
                    "inspector-state-space-summary",
                    "Creator Aggregate",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{creatorGraph.States.Count} states · {creatorGraph.AcceptedTransitions.Count} accepted / {creatorGraph.RejectedTransitions.Count} guarded"),
                    control: StatusWord(
                        creatorGraph.IsHealthy ? StatusKind.Done : StatusKind.Error,
                        creatorGraph.IsHealthy ? "Invariants Healthy" : $"{creatorGraph.Violations.Count} Violation(s)"),
                    icon: "git-branch"),
            ]);
        yield return StateGraphView(creatorGraph);
    }

    private static IEnumerable<Node> RenderScenariosTab(CreatorWorkspaceState state, Inspection inspection)
    {
        var alias = inspection.Alias;
        var targetCaption = alias is { Length: > 0 }
            ? $"Unit: {alias}"
            : (state.ActiveBehavior is { } b ? $"Behavior: {b.ScriptId}" : "Select a behavior or unit first.");

        yield return SettingsSection(
            "inspector-scenarios-runner",
            "Scenario Verification",
            [
                SettingRow(
                    "inspector-scenarios-row",
                    "Deterministic Runner",
                    targetCaption,
                    control: Button("Run scenario", Icons.Play)
                        .Key("run-scenario")
                        .Small()
                        .Guard(state.RequiresSelectedNode)
                        .Sends(new CreatorScenario(alias ?? "")),
                    icon: Icons.Play),
            ]);

        if (state.ActiveBehavior is { } activeBehavior && !string.IsNullOrWhiteSpace(activeBehavior.FeatureText))
        {
            yield return CodeFeatureBlock(activeBehavior.FeatureFileName, activeBehavior.FeatureText, "gherkin", maxHeight: 180);
        }

        if (state.Transcript is { Length: > 0 } transcript)
        {
            yield return CodeFeatureBlock("Scenario transcript", transcript, "text", maxHeight: 240);
        }
    }

    private static void RenderApprovalGates(
        List<Node> children,
        CreatorWorkspaceState state,
        Inspection inspection,
        Approval[] approvals)
    {
        if (approvals.Length == 0)
        {
            return;
        }

        var alias = inspection.Alias;

        var relevant = state.Selected is null
            ? approvals
            : approvals.Where(a =>
                (alias is not null && a.Subject == alias) ||
                a.Subject == App ||
                a.Detail.Contains(App, StringComparison.OrdinalIgnoreCase)).ToArray();

        if (relevant.Length == 0)
        {
            return;
        }

        var gateItems = new List<Node>(relevant.Length * 2);
        foreach (var apprv in relevant)
        {
            var visual = VisualCatalog.ForApproval(apprv.Subject);
            var rows = new List<ApprovalRowNode>
            {
                new("Subject", "", apprv.Subject),
                new("Kind", "", apprv.Kind.ToString()),
            };
            if (!string.IsNullOrWhiteSpace(apprv.TraceId))
            {
                rows.Add(new("Trace", "", apprv.TraceId));
            }

            gateItems.Add(ApprovalCard(
                key: $"gate:{apprv.PlanId}",
                id: apprv.PlanId,
                title: apprv.Title,
                summary: apprv.Detail,
                rows: rows,
                systemName: "Confirmations",
                status: "pending",
                icon: visual.IconKey,
                capabilityLabel: visual.Label));
            gateItems.Add(HStack(Space.Sm)[
                Button("Approve & Promote", Icons.Check)
                    .Key($"approve:{apprv.PlanId}")
                    .Small()
                    .Sends(new CreatorApprove(apprv.PlanId)),
                GhostButton("Reject & Abort", "x")
                    .Key($"reject:{apprv.PlanId}")
                    .Small()
                    .Sends(new CreatorReject(apprv.PlanId))
            ]);
        }

        children.Add(SettingsSection(
            "inspector-approval-gates",
            "Pending Approval Gates",
            [
                SettingRow(
                    "inspector-approval-status",
                    "Owner Confirmation Required",
                    "Resolve directly in person on this [OwnerSurface]",
                    control: StatusWord(StatusKind.NeedsYou, string.Create(CultureInfo.InvariantCulture, $"{relevant.Length} pending")),
                    below: VStack(Space.Sm, [.. gateItems]),
                    icon: "shield-alert"),
            ]));
    }

    public static TabStripProps InspectorTabsOf(CreatorWorkspaceState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(
            [.. CreatorWorkspaceState.InspectorTabIds.Select(id => new TabStripItem(id, CreatorWorkspaceState.FormatInspectorTabTitle(id)))],
            AutomationName: "Inspector",
            SelectedId: state.InspectorTab);
    }

    public static QueryTableProps SignalsTableOf(CreatorWorkspaceState state, Inspection inspection, IReadOnlyList<TraceHop> timelineHops)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(timelineHops);
        var steps = ReplayScript.Steps(timelineHops);
        var currentSeq = Cursor(state, steps.Length) is { } at ? steps[at].Sequence : (long?)null;

        QueryTableColumn[] columns;
        QueryTableRow[] rows;
        string title;
        if (inspection.Kind == Selection.Edge && inspection.Signals.Length > 0)
        {
            title = $"Signals · {inspection.Alias ?? inspection.Id}";
            columns = [new("seq", "#"), new("at", "At"), new("publisher", "Publisher"), new("trace", "Trace")];
            rows =
            [
                .. inspection.Signals.Select(s => new QueryTableRow(Seq(s.Sequence),
                [
                    Seq(s.Sequence),
                    s.At.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
                    s.Publisher,
                    s.TraceId ?? string.Empty,
                ])),
            ];
        }
        else if (timelineHops.Count > 0)
        {
            var first = timelineHops.Min(h => h.At);
            title = $"Trace {(state.TraceId is { Length: > 0 } tid ? tid : inspection.Id)}";
            columns = [new("seq", "#"), new("dt", "Δt"), new("publisher", "Publisher"), new("signal", "Signal"), new("cause", "Cause")];
            rows =
            [
                .. timelineHops.Select(h => new QueryTableRow(Seq(h.Sequence),
                [
                    (h.Sequence == currentSeq ? "▶ " : "") + Seq(h.Sequence),
                    string.Create(CultureInfo.InvariantCulture, $"+{(h.At - first).TotalMilliseconds:0}ms"),
                    TraceFold.Indent(h.Depth) + h.Publisher,
                    h.Alias,
                    h.Cause ?? string.Empty,
                ])),
            ];
        }
        else
        {
            title = "Causal Signal Stream";
            columns = [new("seq", "#"), new("signal", "Signal"), new("publisher", "Publisher")];
            rows = [];
        }

        var selected = currentSeq is { } seq && rows.Any(r => r.Id == Seq(seq)) ? Seq(seq) : null;
        return new QueryTableProps(title, columns, AutomationName: "Signals", Rows: rows, SelectedRowId: selected);
    }

    private static string Seq(long sequence) => sequence.ToString(CultureInfo.InvariantCulture);

    private static long? Cursor(CreatorWorkspaceState state, int stepCount)
        => state.ReplayCursor is { } c && stepCount > 0 ? Math.Clamp(c, 0, stepCount - 1) : null;

    internal static string[] OrderedFiles(IReadOnlyDictionary<string, string> files)
        => [.. files.Keys.Where(k => k.EndsWith(".feature", StringComparison.Ordinal)).Order(StringComparer.Ordinal)
            .Concat(files.Keys.Where(k => k.EndsWith(".cs", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            .Concat(files.Keys.Order(StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Where(files.ContainsKey)];

    internal static string? ResolveActiveFile(string? preferred, string[] orderedFiles)
        => preferred is not null && orderedFiles.Contains(preferred, StringComparer.Ordinal)
            ? preferred
            : orderedFiles.FirstOrDefault(f => f.EndsWith(".cs", StringComparison.Ordinal)) ?? orderedFiles.FirstOrDefault();

    internal static string InferLanguage(string fileName)
        => fileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? "csharp"
            : fileName.EndsWith(".feature", StringComparison.OrdinalIgnoreCase) ? "gherkin"
            : fileName.EndsWith(".dart", StringComparison.OrdinalIgnoreCase) ? "dart"
            : fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? "json"
            : fileName.EndsWith(".sql", StringComparison.OrdinalIgnoreCase) ? "sql"
            : fileName.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) ? "yaml"
            : fileName.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ? "typescript"
            : "markdown";
}
