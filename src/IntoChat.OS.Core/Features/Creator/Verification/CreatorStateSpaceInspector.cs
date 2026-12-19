using System.Globalization;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Accordant-inspired State-Space &amp; Live Behavior Graph Inspector for Creator v2:
/// unfolds <see cref="CreatorWorkspaceState"/> via <see cref="AggregateExplorer{TState}"/>,
/// projects <see cref="UiStateGraphSnapshot"/> graphs from <see cref="IUiIntrospector"/>,
/// and synthesizes 3D <see cref="BrainSceneNode"/> capability/signal/guard graphs from
/// <see cref="IBehaviorHost.InspectCapabilities"/> and structural C# syntax inspection.
/// </summary>
public static class CreatorStateSpaceInspector
{
    private static readonly Lazy<StateGraph> CachedCreatorGraph = new(BuildCreatorGraph);

    public static StateGraph CreatorGraph => CachedCreatorGraph.Value;

    private static StateGraph BuildCreatorGraph()
    {
        var initial = new CreatorWorkspaceState();
        var states = new List<StateGraphNode>();
        var stateIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var transitions = new List<StateGraphTransition>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var violations = new List<ExplorerViolation>();
        var queue = new Queue<(StateGraphNode Node, CreatorWorkspaceState State)>();

        string Fingerprint(CreatorWorkspaceState s) => $"{s.InspectorTab}|{s.CanvasMode}|{s.ShowStateGraph}|{s.ReplayCursor}|{s.ReplayStepCount}|{s.SkillTab}";
        string Label(CreatorWorkspaceState s) => $"{s.CanvasMode}/{s.InspectorTab}";

        var s0 = new StateGraphNode("s0", 0, 0, Label(initial), Fingerprint(initial));
        states.Add(s0);
        stateIds[s0.Fingerprint] = s0.Id;
        queue.Enqueue((s0, initial));

        while (queue.Count > 0)
        {
            var (curNode, curState) = queue.Dequeue();
            if (!curState.ValidReplayCursor || !curState.ValidInspectorTab || !curState.ValidCanvasMode || !curState.ConsistentStateGraphFlag)
            {
                violations.Add(new ExplorerViolation(curNode.Id, curNode.Label, "Invariant", "CreatorWorkspaceState", "Creator state invariant violated."));
            }

            (string Cmd, Decision<CreatorWorkspaceState> Outcome)[] steps =
            [
                ("ToggleStateGraph()", curState.ToggleStateGraph()),
                ("SelectInspectorTab(\"state\")", curState.SelectInspectorTab("state")),
                ("SelectInspectorTab(\"source\")", curState.SelectInspectorTab("source")),
                ("SelectInspectorTab(\"signals\")", curState.SelectInspectorTab("signals")),
                ("SelectInspectorTab(\"state-graph\")", curState.SelectInspectorTab("state-graph")),
                ("SelectInspectorTab(\"scenarios\")", curState.SelectInspectorTab("scenarios")),
                ("SelectInspectorTab(\"invalid\")", curState.SelectInspectorTab("invalid")),
                ("SwitchCanvasMode(\"skills\")", curState.SwitchCanvasMode("skills")),
                ("SwitchCanvasMode(\"brain\")", curState.SwitchCanvasMode("brain")),
                ("SwitchCanvasMode(\"state\")", curState.SwitchCanvasMode("state")),
                ("SwitchCanvasMode(\"live\")", curState.SwitchCanvasMode("live")),
                ("SwitchCanvasMode(\"invalid\")", curState.SwitchCanvasMode("invalid")),
                ("StepTimeline(\"next\", 0)", curState.StepTimeline("next", 0)),
                ("StepTimeline(\"next\", 4)", curState.StepTimeline("next", 4)),
            ];

            foreach (var (cmd, outcome) in steps)
            {
                if (outcome.IsRefused)
                {
                    if (seen.Add($"{curNode.Id}|{cmd}|refused"))
                    {
                        transitions.Add(new StateGraphTransition(curNode.Id, curNode.Id, cmd, false, [], outcome.Rejection.Rules, outcome.Rejection.Messages));
                    }
                    continue;
                }

                var next = outcome.Next!;
                var fp = Fingerprint(next);
                if (!stateIds.TryGetValue(fp, out var targetId))
                {
                    if (states.Count >= 24) { continue; }
                    targetId = $"s{states.Count}";
                    var nextNode = new StateGraphNode(targetId, states.Count, curNode.Depth + 1, Label(next), fp);
                    states.Add(nextNode);
                    stateIds[fp] = targetId;
                    queue.Enqueue((nextNode, next));
                }

                if (seen.Add($"{curNode.Id}|{cmd}|{targetId}"))
                {
                    transitions.Add(new StateGraphTransition(curNode.Id, targetId, cmd, true, [], [], []));
                }
            }
        }

        return new StateGraph(nameof(CreatorWorkspaceState), typeof(CreatorWorkspaceState).FullName!, states, transitions, violations, false);
    }

    /// <summary>
    /// Inspects a C# behavior script using <see cref="BehaviorCapabilities"/> from <see cref="IBehaviorHost.InspectCapabilities"/>
    /// (falling back to structural C# syntax inspection when no host capability snapshot is provided).
    /// </summary>
    public static UnitStateSpaceSummary AnalyzeBehaviorSource(
        string scriptId,
        string csharpSource,
        BehaviorCapabilities? capabilities = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        var source = csharpSource ?? string.Empty;
        var structural = ScanCSharpStructure(source);

        var triggers = capabilities?.SubscribedSignals is { Length: > 0 } sigs
            ? sigs
            : [.. structural.Triggers];
        var caps = capabilities?.ScopedContracts is { Length: > 0 } scoped
            ? scoped
            : [.. structural.Capabilities];
        var commands = structural.Commands.Length > 0
            ? structural.Commands
            : triggers.Select(static s => $"On<{s}>").ToArray();
        var events = structural.Events;
        var rules = capabilities?.PersonOnlyCalls is { Length: > 0 } personOnly
            ? [.. structural.Rules.Concat(personOnly.Select(static p => $"person_only:{p}")).Distinct(StringComparer.Ordinal)]
            : structural.Rules;

        return new UnitStateSpaceSummary(
            scriptId,
            structural.StateType,
            commands,
            rules,
            events)
        {
            Triggers = triggers,
            Capabilities = caps,
        };
    }

    public static UnitStateSpaceSummary AnalyzeUnitSource(string alias, IReadOnlyDictionary<string, string> files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(files);

        var csText = string.Join("\n\n", files
            .Where(kv => kv.Key.EndsWith(".cs", StringComparison.Ordinal))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Value));

        if (string.IsNullOrWhiteSpace(csText))
        {
            return new UnitStateSpaceSummary(alias, null, [], [], []);
        }

        var scanned = ScanCSharpStructure(csText);
        return new UnitStateSpaceSummary(
            alias,
            scanned.StateType,
            scanned.Commands,
            scanned.Rules,
            scanned.Events)
        {
            Triggers = scanned.Triggers,
            Capabilities = scanned.Capabilities,
        };
    }

    public static double? ComputeTranscriptPassRate(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript))
        {
            return null;
        }

        var passed = 0;
        var failed = 0;
        foreach (var rawLine in transcript.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawLine.StartsWith('✓'))
            {
                passed++;
            }
            else if (rawLine.StartsWith('✗') || rawLine.StartsWith('✕'))
            {
                failed++;
            }
        }

        if (passed + failed == 0)
        {
            if (transcript.Contains("did not run", StringComparison.OrdinalIgnoreCase)
                || transcript.Contains("not a loaded unit", StringComparison.OrdinalIgnoreCase))
            {
                return 0.0;
            }

            return null;
        }

        return Math.Clamp((double)passed / (passed + failed), 0.0, 1.0);
    }

    public static int ResolvePassPercent(Inspection inspection, string? transcript = null)
    {
        ArgumentNullException.ThrowIfNull(inspection);

        if (ComputeTranscriptPassRate(transcript) is { } transcriptRate)
        {
            return (int)Math.Round(transcriptRate * 100.0);
        }

        if (inspection.ScenarioPassRate is { } explicitRate)
        {
            return (int)Math.Round(Math.Clamp(explicitRate, 0.0, 1.0) * 100.0);
        }

        if (inspection.IntrospectedGraph is { } introspected)
        {
            return introspected.IsHealthy ? 100 : 0;
        }

        if (inspection.DeployedUnit is { } deployed)
        {
            if (deployed.Status == DeployStatus.Failed) { return 0; }
            if (deployed.Status == DeployStatus.Staged) { return 75; }
            if (!string.IsNullOrWhiteSpace(inspection.FailureSummary)
                && !inspection.FailureSummary.Contains("no recorded failures", StringComparison.OrdinalIgnoreCase))
            {
                return 50;
            }

            return 100;
        }

        if (inspection.Synapse is { } syn)
        {
            if (string.Equals(syn.LastRun, "Failed", StringComparison.OrdinalIgnoreCase))
            {
                return syn.Runs > 1 ? 50 : 0;
            }

            if (string.Equals(syn.LastRun, "Succeeded", StringComparison.OrdinalIgnoreCase))
            {
                return 100;
            }

            return syn.Runs > 0 ? 75 : 100;
        }

        if (inspection.Files.Length > 0)
        {
            return inspection.Id.StartsWith("draft:", StringComparison.Ordinal) ? 50 : 100;
        }

        return 100;
    }

    public static bool HasInspectableUnitOrSynapse(
        CreatorWorkspaceState state,
        Inspection inspection)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(inspection);

        if (state.Selected is { Kind: Selection.Node })
        {
            if (inspection.Files.Length > 0
                || inspection.Synapse is not null
                || inspection.DeployedUnit is not null
                || inspection.IntrospectedGraph is { States.Length: > 0 })
            {
                return true;
            }
        }

        return false;
    }

    public static bool ShouldProjectLiveSynapseScene(
        CreatorWorkspaceState state,
        Inspection inspection)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(inspection);

        if (state.Selected is { Kind: Selection.Node } sel)
        {
            if (sel.Id.StartsWith(Selection.SynapsePrefix, StringComparison.Ordinal))
            {
                return true;
            }

            if (inspection.Synapse is not null
                || inspection.DeployedUnit is not null
                || inspection.IntrospectedGraph is { States.Length: > 0 }
                || inspection.Files.Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    public static Card RenderUnitSummaryCard(string alias, IReadOnlyDictionary<string, string> files)
        => RenderUnitSummaryCard(alias, files, null, null);

    public static Card RenderUnitSummaryCard(
        string alias,
        IReadOnlyDictionary<string, string> files,
        Inspection? inspection,
        string? transcript = null)
    {
        var summary = AnalyzeUnitSource(alias, files);
        var creatorGraph = CreatorGraph;
        var passPct = inspection is null ? 100 : ResolvePassPercent(inspection, transcript);

        var subtitle = summary.StateType is { Length: > 0 } st
            ? string.Create(CultureInfo.InvariantCulture, $"State: {st} · {summary.Commands.Count} transition(s) · {summary.Rules.Count} guard rule(s) · {passPct}% pass")
            : summary.Commands.Count > 0 || summary.Triggers.Count > 0
                ? string.Create(CultureInfo.InvariantCulture, $"Behavior: {alias} · {summary.Triggers.Count} trigger(s) · {summary.Commands.Count} reaction(s) · {passPct}% pass")
                : string.Create(CultureInfo.InvariantCulture, $"Creator Aggregate: {creatorGraph.States.Count} reachable state(s), {creatorGraph.AcceptedTransitions.Count} accepted / {creatorGraph.RejectedTransitions.Count} refused edge(s)");

        var pills = new List<Node>
        {
            StatusPill(
                passPct >= 100 && creatorGraph.IsHealthy ? StatusKind.Done : (passPct == 0 ? StatusKind.Error : StatusKind.Working),
                creatorGraph.IsHealthy ? string.Create(CultureInfo.InvariantCulture, $"Invariants Healthy · {passPct}%") : $"{creatorGraph.Violations.Count} Violation(s)"),
        };

        if (summary.Triggers.Count > 0)
        {
            pills.Add(StatusPill(StatusKind.Working, $"Triggers: {string.Join(", ", summary.Triggers)}"));
        }

        if (summary.Commands.Count > 0)
        {
            pills.Add(StatusPill(StatusKind.Idle, $"{summary.Commands.Count} Command(s)"));
        }

        if (summary.Rules.Count > 0)
        {
            pills.Add(StatusPill(StatusKind.NeedsYou, $"Rules: {string.Join(", ", summary.Rules)}"));
        }

        return (Card)Card("Aggregate State Graph", subtitle)[
            HStack(Space.Sm, [.. pills]),
            summary.Commands.Count > 0
                ? VStack(Space.Xs, [.. summary.Commands.Select(cmd =>
                    MutedText($"{summary.StateType ?? alias} → {cmd} ⇒ {(summary.Events.Count > 0 ? string.Join(", ", summary.Events) : "Store(next)")}"))])
                : MutedText($"Unfolded {creatorGraph.States.Count} reachable state(s), {creatorGraph.AcceptedTransitions.Count} accepted & {creatorGraph.RejectedTransitions.Count} rule-refused self-loop transition(s).")
        ].ToNode();
    }

    public static BrainSceneNode RenderUnitStateScene(string alias, IReadOnlyDictionary<string, string> files)
        => RenderUnitStateScene(alias, files, passPct: 100, synapse: null);

    public static BrainSceneNode RenderInspectionScene(
        CreatorWorkspaceState state,
        Inspection inspection)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(inspection);

        var passPct = ResolvePassPercent(inspection, state.Transcript);

        if (inspection.Files.Length > 0 && inspection.Alias is { Length: > 0 } fileAlias)
        {
            return RenderUnitStateScene(fileAlias, inspection.FileMap(), passPct, inspection.Synapse);
        }

        if (inspection.IntrospectedGraph is { States.Length: > 0 } introspected)
        {
            return RenderIntrospectedGraphScene(introspected, passPct);
        }

        if (inspection.Synapse is { Form: CreatorSynapseForm.Flow or CreatorSynapseForm.Workflow } flowOrWorkflow)
        {
            return RenderWorkflowOrFlowScene(flowOrWorkflow.Name, flowOrWorkflow, passPct);
        }

        if (inspection.Synapse is { } syn)
        {
            return RenderCatalogSynapseScene(syn, passPct);
        }

        if (inspection.Alias is { Length: > 0 } unitAlias && inspection.DeployedUnit is not null)
        {
            return RenderCatalogSynapseScene(
                new CreatorSynapseDefinition($"reaction:{unitAlias}", CreatorSynapseForm.Reaction, unitAlias, "Deployed behavior unit", 1, "Succeeded"),
                passPct);
        }

        return StateGraphView(CreatorGraph);
    }

    public static BrainSceneNode RenderUnitStateScene(
        string alias,
        IReadOnlyDictionary<string, string> files,
        int passPct,
        CreatorSynapseDefinition? synapse = null)
    {
        var clampedPct = Math.Clamp(passPct, 0, 100);
        var summary = AnalyzeUnitSource(alias, files);
        if (summary.Commands.Count == 0
            && summary.Triggers.Count == 0
            && summary.Capabilities.Count == 0
            && summary.StateType is null)
        {
            return synapse is not null
                ? RenderCatalogSynapseScene(synapse, clampedPct)
                : StateGraphView(CreatorGraph);
        }

        var coreStatus = clampedPct == 0 ? "error" : (clampedPct >= 100 ? "done" : "working");
        var stateLabel = summary.StateType ?? synapse?.Name ?? alias;
        var stateNodeId = $"state:{stateLabel}";
        var nodes = new List<BrainGraphNode>();
        var synapses = new List<BrainGraphSynapse>();

        for (var t = 0; t < summary.Triggers.Count; t++)
        {
            var trigger = summary.Triggers[t];
            var triggerId = $"trigger:{t}:{trigger}";
            var trigY = (t - ((summary.Triggers.Count - 1) / 2.0)) * 112.0;
            nodes.Add(new BrainGraphNode(
                Id: triggerId,
                Label: trigger,
                Uri: $"signal://{alias}/{trigger}",
                Kind: "unit",
                X: -250,
                Y: trigY,
                Z: 0,
                Status: string.Create(CultureInfo.InvariantCulture, $"active · {clampedPct}%"),
                Subtitle: "Trigger Signal"));
            synapses.Add(new BrainGraphSynapse(triggerId, stateNodeId, trigger, Active: true));
        }

        var opTotal = summary.Commands.Count + summary.Capabilities.Count;
        nodes.Add(new BrainGraphNode(
            Id: stateNodeId,
            Label: stateLabel,
            Uri: $"state://{alias}/{stateNodeId}",
            Kind: "initial",
            X: 0,
            Y: 0,
            Z: 0,
            Status: string.Create(CultureInfo.InvariantCulture, $"{coreStatus} · {clampedPct}%"),
            Subtitle: string.Create(CultureInfo.InvariantCulture, $"{opTotal} transition(s) · {clampedPct}% pass")));

        var operations = summary.Commands
            .Concat(summary.Capabilities.Where(cap => !summary.Commands.Any(c => c.Contains(cap, StringComparison.Ordinal))))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var totalRightNodes = operations.Count + summary.Candidates.Count;

        for (var i = 0; i < operations.Count; i++)
        {
            var op = operations[i];
            var nextId = $"next:{i}:{op}";
            var centeredY = (i - ((Math.Max(1, totalRightNodes) - 1) / 2.0)) * 108.0;
            var isVerifyLike = op.Contains("Verify", StringComparison.OrdinalIgnoreCase);
            nodes.Add(new BrainGraphNode(
                Id: nextId,
                Label: op,
                Uri: $"state://{alias}/{nextId}",
                Kind: isVerifyLike ? "verify" : "state",
                X: 250,
                Y: centeredY,
                Z: 0,
                Status: string.Create(CultureInfo.InvariantCulture, $"{coreStatus} · {clampedPct}%"),
                Subtitle: summary.Events.Count > 0 ? string.Join(", ", summary.Events) : "Accepted path"));
            synapses.Add(new BrainGraphSynapse(stateNodeId, nextId, op, Active: true));
        }

        for (var c = 0; c < summary.Candidates.Count; c++)
        {
            var cand = summary.Candidates[c];
            var candIdx = operations.Count + c;
            var candId = $"candidate:{c}:{cand}";
            var centeredY = (candIdx - ((Math.Max(1, totalRightNodes) - 1) / 2.0)) * 108.0;
            nodes.Add(new BrainGraphNode(
                Id: candId,
                Label: cand,
                Uri: $"state://{alias}/{candId}",
                Kind: "worktree",
                X: 250,
                Y: centeredY,
                Z: 0,
                Status: string.Create(CultureInfo.InvariantCulture, $"standby · {clampedPct}%"),
                Subtitle: "Candidate approval path"));
            synapses.Add(new BrainGraphSynapse(stateNodeId, candId, $"candidate:{cand}", Active: false));
        }

        foreach (var rule in summary.Rules)
        {
            synapses.Add(new BrainGraphSynapse(stateNodeId, stateNodeId, $"Guard [refused: {rule}]", Active: false));
        }

        return new BrainSceneNode(nodes, synapses, stateNodeId)
        {
            PauseRotation = true,
        };
    }

    public static BrainSceneNode RenderIntrospectedGraphScene(UiStateGraphSnapshot snapshot, int passPct = 100)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var clampedPct = Math.Clamp(passPct, 0, 100);
        const int maxRowsPerSubColumn = 4;
        const double xStep = 230.0;
        const double yStep = 124.0;

        var nodes = new List<BrainGraphNode>(snapshot.States.Length);
        var byDepth = snapshot.States.GroupBy(s => s.Depth).OrderBy(g => g.Key).ToList();

        var currentBaseX = 0.0;
        foreach (var depthGroup in byDepth)
        {
            var siblings = depthGroup.ToList();
            var subColumnCount = Math.Max(1, (int)Math.Ceiling(siblings.Count / (double)maxRowsPerSubColumn));
            for (var idx = 0; idx < siblings.Count; idx++)
            {
                var st = siblings[idx];
                var subCol = idx / maxRowsPerSubColumn;
                var subRow = idx % maxRowsPerSubColumn;
                var rowsInSubCol = Math.Min(maxRowsPerSubColumn, siblings.Count - (subCol * maxRowsPerSubColumn));
                var centeredY = (subRow - ((rowsInSubCol - 1) / 2.0)) * yStep;
                var x = currentBaseX + (subCol * xStep);
                var isInitial = st.Depth == 0 && idx == 0;
                var status = !snapshot.IsHealthy
                    ? $"error · {clampedPct}%"
                    : isInitial
                        ? string.Create(CultureInfo.InvariantCulture, $"done · {clampedPct}%")
                        : string.Create(CultureInfo.InvariantCulture, $"active · {clampedPct}%");

                nodes.Add(new BrainGraphNode(
                    Id: st.Id,
                    Label: st.Label,
                    Uri: $"state://{snapshot.Name}/{st.Id}",
                    Kind: isInitial ? "initial" : "state",
                    X: x,
                    Y: centeredY,
                    Z: 0,
                    Status: status,
                    Subtitle: string.Create(CultureInfo.InvariantCulture, $"depth {st.Depth} · {clampedPct}%")));
            }

            currentBaseX += subColumnCount * xStep;
        }

        var synapses = new List<BrainGraphSynapse>(snapshot.Transitions.Length);
        foreach (var edge in snapshot.Transitions)
        {
            var label = edge.Accepted
                ? (edge.Signals.Length > 0 ? $"{edge.Command} -> {string.Join(", ", edge.Signals)}" : edge.Command)
                : $"{edge.Command} [refused: {(edge.BrokenRules.Length > 0 ? string.Join(", ", edge.BrokenRules) : "guard_rule")}]";
            synapses.Add(new BrainGraphSynapse(edge.FromId, edge.ToId, label, Active: edge.Accepted));
        }

        return new BrainSceneNode(nodes, synapses, snapshot.States.FirstOrDefault()?.Id)
        {
            PauseRotation = true,
        };
    }

    private static BrainSceneNode RenderWorkflowOrFlowScene(
        string name,
        CreatorSynapseDefinition? definition,
        int passPct)
    {
        var clampedPct = Math.Clamp(passPct, 0, 100);
        string[] steps = ["trigger", "execute", "approval-gate", "complete"];
        var nodes = new List<BrainGraphNode>(steps.Length);
        var synapses = new List<BrainGraphSynapse>();

        for (var i = 0; i < steps.Length; i++)
        {
            var step = steps[i];
            var stepId = $"step:{i}:{step}";
            var x = (i - ((steps.Length - 1) / 2.0)) * 220.0;
            var isDone = definition?.Runs > 0 && string.Equals(definition.LastRun, "Succeeded", StringComparison.OrdinalIgnoreCase);
            var status = isDone
                ? "done · 100%"
                : string.Create(CultureInfo.InvariantCulture, $"idle · {clampedPct}%");
            var kind = i == 0
                ? "initial"
                : step.Contains("verify", StringComparison.OrdinalIgnoreCase)
                    ? "verify"
                    : step.Contains("pr", StringComparison.OrdinalIgnoreCase)
                        ? "pr"
                        : "slice";

            nodes.Add(new BrainGraphNode(
                Id: stepId,
                Label: step,
                Uri: $"flow://{name}/{step}",
                Kind: kind,
                X: x,
                Y: 0,
                Z: 0,
                Status: status,
                Subtitle: $"{definition?.Form.ToString() ?? "Workflow"} · {name}"));

            if (i > 0)
            {
                var prevId = $"step:{i - 1}:{steps[i - 1]}";
                var activeEdge = isDone || i == 1;
                var label = activeEdge ? $"advance:{step}" : $"candidate:{step}";
                synapses.Add(new BrainGraphSynapse(prevId, stepId, label, Active: activeEdge));
            }

            if (step.Contains("approv", StringComparison.OrdinalIgnoreCase)
                || step.Contains("install", StringComparison.OrdinalIgnoreCase))
            {
                synapses.Add(new BrainGraphSynapse(stepId, stepId, $"{step} [refused: person_confirmation_required]", Active: false));
            }
        }

        return new BrainSceneNode(nodes, synapses, nodes[0].Id)
        {
            PauseRotation = true,
        };
    }

    private static BrainSceneNode RenderCatalogSynapseScene(CreatorSynapseDefinition synapse, int passPct)
    {
        var clampedPct = Math.Clamp(passPct, 0, 100);
        var triggerId = $"trigger:{synapse.Id}";
        var hubId = $"synapse-hub:{synapse.Id}";
        var actionId = $"action:{synapse.Id}";
        var candidateId = $"candidate:{synapse.Id}";

        var nodes = new List<BrainGraphNode>
        {
            new(
                Id: triggerId,
                Label: synapse.Form == CreatorSynapseForm.App ? "Command / Tick" : "Signal Trigger",
                Uri: $"signal://{synapse.Name}/trigger",
                Kind: "unit",
                X: -240,
                Y: 0,
                Z: 0,
                Status: string.Create(CultureInfo.InvariantCulture, $"active · {clampedPct}%"),
                Subtitle: $"{synapse.Form} Ingress"),
            new(
                Id: hubId,
                Label: synapse.Name,
                Uri: $"synapse://{synapse.Id}",
                Kind: synapse.Form == CreatorSynapseForm.App ? "app" : "initial",
                X: 0,
                Y: 0,
                Z: 0,
                Status: string.Create(CultureInfo.InvariantCulture, $"{(clampedPct == 0 ? "error" : "done")} · {clampedPct}%"),
                Subtitle: string.IsNullOrWhiteSpace(synapse.Description)
                    ? string.Create(CultureInfo.InvariantCulture, $"{synapse.Form} · {synapse.Runs} run(s)")
                    : synapse.Description),
            new(
                Id: actionId,
                Label: synapse.Form == CreatorSynapseForm.App ? "Publish View & State" : "Commit Reaction",
                Uri: $"synapse://{synapse.Id}/commit",
                Kind: "verify",
                X: 240,
                Y: -56,
                Z: 0,
                Status: string.Create(CultureInfo.InvariantCulture, $"done · {clampedPct}%"),
                Subtitle: synapse.LastRun ?? "Accepted path"),
            new(
                Id: candidateId,
                Label: "Draft / Dry-Run",
                Uri: $"synapse://{synapse.Id}/draft",
                Kind: "worktree",
                X: 240,
                Y: 56,
                Z: 0,
                Status: string.Create(CultureInfo.InvariantCulture, $"standby · {clampedPct}%"),
                Subtitle: "Candidate preview"),
        };

        var synapses = new List<BrainGraphSynapse>
        {
            new(triggerId, hubId, $"wake:{synapse.Name}", Active: true),
            new(hubId, actionId, $"apply:{synapse.Name}", Active: true),
            new(hubId, candidateId, $"candidate:preview-{synapse.Name}", Active: false),
            new(hubId, hubId, $"{synapse.Name} [refused: policy_guard]", Active: false),
        };

        return new BrainSceneNode(nodes, synapses, hubId)
        {
            PauseRotation = true,
        };
    }

    // ── Deterministic Structural C# Scanner (replaces legacy regex scraping) ──

    private static StructuralScan ScanCSharpStructure(string csText)
    {
        if (string.IsNullOrWhiteSpace(csText))
        {
            return new StructuralScan(null, [], [], [], [], []);
        }

        string? stateType = null;
        var triggers = new List<string>();
        var commands = new List<string>();
        var capabilities = new List<string>();
        var rules = new List<string>();
        var events = new List<string>();

        var lines = csText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var nextIsOnHandler = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            // State record / Neuron<TState>
            if (stateType is null)
            {
                if (TryExtractTypeAfterToken(line, "record ", out var recName)
                    && (line.Contains("State", StringComparison.Ordinal) || (i > 0 && lines[i - 1].Contains("[State", StringComparison.Ordinal))))
                {
                    stateType = recName;
                }
                else if (TryExtractGenericArgument(line, "Neuron<", out var nState)
                    || TryExtractGenericArgument(line, "AggregateScreen<", out nState)
                    || TryExtractGenericArgument(line, "ConnectionNeuron<", out nState))
                {
                    stateType = nState;
                }
            }

            // Canonical Behavior Script: Brain.On<TSignal>(...)
            ScanAllGenericCalls(line, "Brain.On<", sig =>
            {
                triggers.Add(sig);
                commands.Add($"On<{sig}>");
            });

            // Canonical Behavior Script: Brain.Get<TContract>(...) / Get<TContract>(...)
            ScanAllGenericCalls(line, "Brain.Get<", capabilities.Add);
            if (!line.Contains("Brain.Get<", StringComparison.Ordinal))
            {
                ScanAllGenericCalls(line, "Get<", capabilities.Add);
            }

            // Follow<TContract, TSignal>(...)
            if (TryExtractGenericArguments(line, "Follow<", out var followArgs) && followArgs.Length >= 2)
            {
                capabilities.Add(followArgs[0]);
                triggers.Add(followArgs[1]);
            }

            // [On] handler method
            if (line.Contains("[On]", StringComparison.Ordinal) || line.Contains("[DigitalBrain.Neurons.On]", StringComparison.Ordinal))
            {
                nextIsOnHandler = true;
            }
            if (nextIsOnHandler && TryExtractMethodAndFirstParam(line, out var methodName, out var paramType))
            {
                nextIsOnHandler = false;
                if (!string.IsNullOrEmpty(paramType))
                {
                    triggers.Add(paramType);
                    commands.Add($"{methodName} ({paramType})");
                }
                else
                {
                    commands.Add(methodName);
                }
            }

            // Reaction<TState> static method
            if (line.Contains("Reaction<", StringComparison.Ordinal)
                && TryExtractMethodAndFirstParam(line, out var reactionMethod, out _))
            {
                commands.Add(reactionMethod);
            }

            // Decision<TState> method
            if (line.Contains("Decision<", StringComparison.Ordinal)
                && TryExtractMethodAndFirstParam(line, out var decisionMethod, out _))
            {
                commands.Add(decisionMethod);
            }

            // Rules & policy guards
            if (TryExtractQuotedArgument(line, "Decision.Rule(", out var ruleName))
            {
                rules.Add(ruleName);
            }
            if (TryExtractQuotedArgument(line, "Policies.Guard(", out var policyName))
            {
                rules.Add("policy_guard");
                if (!string.IsNullOrEmpty(policyName))
                {
                    rules.Add($"policy:{policyName}");
                }
            }

            // Emitted signals: [Signal("...")] or Brain.Publish(new ...) or PublishAsync(..., new ...)
            if (TryExtractQuotedArgument(line, "[Signal(", out var signalAlias))
            {
                events.Add(signalAlias);
            }
            if ((line.Contains("Brain.Publish(", StringComparison.Ordinal)
                 || line.Contains("PublishAsync(", StringComparison.Ordinal)
                 || line.Contains("Reaction<", StringComparison.Ordinal))
                && TryExtractTypeAfterToken(line, "new ", out var publishedSignal)
                && !string.Equals(publishedSignal, "CancellationToken", StringComparison.Ordinal))
            {
                events.Add(publishedSignal);
            }
        }

        return new StructuralScan(
            stateType,
            [.. commands.Distinct(StringComparer.Ordinal)],
            [.. rules.Distinct(StringComparer.Ordinal)],
            [.. events.Distinct(StringComparer.Ordinal)],
            [.. triggers.Distinct(StringComparer.Ordinal)],
            [.. capabilities.Distinct(StringComparer.Ordinal)]);
    }

    private static void ScanAllGenericCalls(string line, string marker, Action<string> onMatch)
    {
        var idx = 0;
        while ((idx = line.IndexOf(marker, idx, StringComparison.Ordinal)) >= 0)
        {
            var start = idx + marker.Length;
            var end = line.IndexOf('>', start);
            if (end > start)
            {
                var inner = line[start..end].Trim();
                if (inner.Length > 0 && !inner.Contains(',', StringComparison.Ordinal))
                {
                    onMatch(StripNamespace(inner));
                }
                idx = end + 1;
            }
            else
            {
                break;
            }
        }
    }

    private static bool TryExtractGenericArgument(string line, string marker, out string typeName)
    {
        var idx = line.IndexOf(marker, StringComparison.Ordinal);
        if (idx >= 0)
        {
            var start = idx + marker.Length;
            var end = line.IndexOf('>', start);
            if (end > start)
            {
                typeName = StripNamespace(line[start..end].Trim());
                return typeName.Length > 0;
            }
        }

        typeName = string.Empty;
        return false;
    }

    private static bool TryExtractGenericArguments(string line, string marker, out string[] typeNames)
    {
        var idx = line.IndexOf(marker, StringComparison.Ordinal);
        if (idx >= 0)
        {
            var start = idx + marker.Length;
            var end = line.IndexOf('>', start);
            if (end > start)
            {
                typeNames = [.. line[start..end].Split(',').Select(static s => StripNamespace(s.Trim())).Where(static s => s.Length > 0)];
                return typeNames.Length > 0;
            }
        }

        typeNames = [];
        return false;
    }

    private static bool TryExtractTypeAfterToken(string line, string token, out string typeName)
    {
        var idx = line.IndexOf(token, StringComparison.Ordinal);
        if (idx >= 0)
        {
            var rest = line[(idx + token.Length)..].TrimStart();
            var end = 0;
            while (end < rest.Length && (char.IsLetterOrDigit(rest[end]) || rest[end] is '_' or '.'))
            {
                end++;
            }
            if (end > 0)
            {
                typeName = StripNamespace(rest[..end]);
                return typeName.Length > 0;
            }
        }

        typeName = string.Empty;
        return false;
    }

    private static bool TryExtractMethodAndFirstParam(string line, out string methodName, out string paramType)
    {
        methodName = string.Empty;
        paramType = string.Empty;

        var openParen = line.IndexOf('(', StringComparison.Ordinal);
        if (openParen <= 0)
        {
            return false;
        }

        var beforeParen = line[..openParen].TrimEnd();
        var lastSpace = beforeParen.LastIndexOf(' ');
        if (lastSpace < 0 || lastSpace + 1 >= beforeParen.Length)
        {
            return false;
        }

        var candidateName = beforeParen[(lastSpace + 1)..].Trim();
        if (candidateName.Length == 0 || !char.IsLetter(candidateName[0]))
        {
            return false;
        }

        methodName = candidateName;
        var closeParen = line.IndexOf(')', openParen + 1);
        if (closeParen > openParen + 1)
        {
            var firstParam = line[(openParen + 1)..closeParen].Split(',')[0].Trim();
            var parts = firstParam.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                paramType = StripNamespace(parts[^2]);
            }
        }

        return true;
    }

    private static bool TryExtractQuotedArgument(string line, string marker, out string value)
    {
        var idx = line.IndexOf(marker, StringComparison.Ordinal);
        if (idx >= 0)
        {
            var q1 = line.IndexOf('"', idx + marker.Length);
            if (q1 >= 0)
            {
                var q2 = line.IndexOf('"', q1 + 1);
                if (q2 > q1)
                {
                    value = line[(q1 + 1)..q2];
                    return true;
                }
            }
        }

        value = string.Empty;
        return false;
    }

    private static string StripNamespace(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot >= 0 && dot + 1 < name.Length ? name[(dot + 1)..] : name;
    }

    private sealed record StructuralScan(
        string? StateType,
        string[] Commands,
        string[] Rules,
        string[] Events,
        string[] Triggers,
        string[] Capabilities);
}

public sealed record UnitStateSpaceSummary(
    string Alias,
    string? StateType,
    IReadOnlyList<string> Commands,
    IReadOnlyList<string> Rules,
    IReadOnlyList<string> Events)
{
    public IReadOnlyList<string> Triggers { get; init; } = [];
    public IReadOnlyList<string> Capabilities { get; init; } = [];
    public IReadOnlyList<string> Candidates { get; init; } = [];
}
