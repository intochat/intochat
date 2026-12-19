using System.Globalization;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Creator;

public static class CreatorStateSpaceInspector
{
    private static readonly Lazy<StateGraph> CachedCreatorGraph = new(CreatorGraphExplorer.BuildCreatorGraph);

    public static StateGraph CreatorGraph => CachedCreatorGraph.Value;

    public static async Task<UnitStateSpaceSummary> AnalyzeViaRoslynAsync(
        IRoslyn? roslyn,
        ICodeGraph? codeGraph,
        string aliasOrScriptId,
        string repositoryPathOrId,
        string? relativeFilePath,
        string? fallbackSource = null,
        BehaviorCapabilities? capabilities = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(aliasOrScriptId);
        var scan = await CSharpSourceScanner.ScanViaRoslynAsync(
            roslyn, codeGraph, repositoryPathOrId, relativeFilePath, fallbackSource, ct).ConfigureAwait(false);
        return BuildSummary(aliasOrScriptId, scan, capabilities);
    }

    public static UnitStateSpaceSummary AnalyzeBehaviorSource(
        string scriptId,
        string csharpSource,
        BehaviorCapabilities? capabilities = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        return BuildSummary(scriptId, CSharpSourceScanner.Scan(csharpSource ?? string.Empty), capabilities);
    }

    public static UnitStateSpaceSummary AnalyzeUnitSource(string alias, IReadOnlyDictionary<string, string> files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(files);
        var csText = string.Join("\n\n", files
            .Where(kv => kv.Key.EndsWith(".cs", StringComparison.Ordinal))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Value));
        return string.IsNullOrWhiteSpace(csText)
            ? new UnitStateSpaceSummary(alias, null, [], [], [])
            : BuildSummary(alias, CSharpSourceScanner.Scan(csText), capabilities: null);
    }

    public static double? ComputeTranscriptPassRate(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) { return null; }
        var passed = 0;
        var failed = 0;
        foreach (var line in transcript.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('✓')) { passed++; }
            else if (line.StartsWith('✗') || line.StartsWith('✕')) { failed++; }
        }
        if (passed + failed == 0)
        {
            return transcript.Contains("did not run", StringComparison.OrdinalIgnoreCase)
                || transcript.Contains("not a loaded unit", StringComparison.OrdinalIgnoreCase) ? 0.0 : null;
        }
        return Math.Clamp((double)passed / (passed + failed), 0.0, 1.0);
    }

    public static int ResolvePassPercent(Inspection inspection, string? transcript = null)
    {
        ArgumentNullException.ThrowIfNull(inspection);
        if (ComputeTranscriptPassRate(transcript) is { } transcriptRate) { return (int)Math.Round(transcriptRate * 100.0); }
        if (inspection.ScenarioPassRate is { } explicitRate) { return (int)Math.Round(Math.Clamp(explicitRate, 0.0, 1.0) * 100.0); }
        if (inspection.IntrospectedGraph is { } introspected) { return introspected.IsHealthy ? 100 : 0; }
        if (inspection.DeployedUnit is { } deployed) { return ResolveDeployedPassPercent(deployed, inspection.FailureSummary); }
        if (inspection.Synapse is { } syn) { return ResolveSynapsePassPercent(syn); }
        return inspection.Files.Length > 0 && inspection.Id.StartsWith("draft:", StringComparison.Ordinal) ? 50 : 100;
    }

    public static bool HasInspectableUnitOrSynapse(CreatorWorkspaceState state, Inspection inspection)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(inspection);
        return state.Selected is { Kind: Selection.Node }
            && (inspection.Files.Length > 0 || inspection.Synapse is not null
                || inspection.DeployedUnit is not null || inspection.IntrospectedGraph is { States.Length: > 0 });
    }

    public static bool ShouldProjectLiveSynapseScene(CreatorWorkspaceState state, Inspection inspection)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(inspection);
        if (state.Selected is not { Kind: Selection.Node } sel) { return false; }
        return sel.Id.StartsWith(Selection.SynapsePrefix, StringComparison.Ordinal)
            || inspection.Synapse is not null || inspection.DeployedUnit is not null
            || inspection.IntrospectedGraph is { States.Length: > 0 } || inspection.Files.Length > 0;
    }

    public static Card RenderUnitSummaryCard(string alias, IReadOnlyDictionary<string, string> files)
        => RenderUnitSummaryCard(alias, files, null, null);

    public static Card RenderUnitSummaryCard(
        string alias, IReadOnlyDictionary<string, string> files, Inspection? inspection, string? transcript = null)
    {
        var summary = AnalyzeUnitSource(alias, files);
        var graph = CreatorGraph;
        var passPct = inspection is null ? 100 : ResolvePassPercent(inspection, transcript);
        var subtitle = BuildCardSubtitle(alias, summary, graph, passPct);
        var pills = BuildCardPills(summary, graph, passPct);
        return (Card)Card("Aggregate State Graph", subtitle)[
            HStack(Space.Sm, [.. pills]),
            summary.Commands.Count > 0
                ? VStack(Space.Xs, [.. summary.Commands.Select(cmd =>
                    MutedText($"{summary.StateType ?? alias} → {cmd} ⇒ {(summary.Events.Count > 0 ? string.Join(", ", summary.Events) : "Store(next)")}"))])
                : MutedText($"Unfolded {graph.States.Count} reachable state(s), {graph.AcceptedTransitions.Count} accepted & {graph.RejectedTransitions.Count} rule-refused self-loop transition(s).")
        ].ToNode();
    }

    public static BrainSceneNode RenderUnitStateScene(string alias, IReadOnlyDictionary<string, string> files)
        => RenderUnitStateScene(alias, files, passPct: 100, synapse: null);

    public static BrainSceneNode RenderUnitStateScene(
        string alias, IReadOnlyDictionary<string, string> files, int passPct, CreatorSynapseDefinition? synapse = null)
    {
        var clampedPct = Math.Clamp(passPct, 0, 100);
        var summary = AnalyzeUnitSource(alias, files);
        if (summary.Commands.Count == 0 && summary.Triggers.Count == 0 && summary.Capabilities.Count == 0 && summary.StateType is null)
        {
            return synapse is not null ? GraphSceneLayout.BuildCatalogSynapseScene(synapse, clampedPct) : StateGraphView(CreatorGraph);
        }
        return GraphSceneLayout.BuildUnitStateScene(alias, summary, clampedPct, synapse);
    }

    public static BrainSceneNode RenderIntrospectedGraphScene(UiStateGraphSnapshot snapshot, int passPct = 100)
        => GraphSceneLayout.BuildIntrospectedGraphScene(snapshot, passPct);

    public static BrainSceneNode RenderInspectionScene(CreatorWorkspaceState state, Inspection inspection)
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
            return GraphSceneLayout.BuildIntrospectedGraphScene(introspected, passPct);
        }
        if (inspection.Synapse is { Form: CreatorSynapseForm.Flow or CreatorSynapseForm.Workflow } flow)
        {
            return GraphSceneLayout.BuildWorkflowOrFlowScene(flow.Name, flow, passPct);
        }
        if (inspection.Synapse is { } syn) { return GraphSceneLayout.BuildCatalogSynapseScene(syn, passPct); }
        if (inspection.Alias is { Length: > 0 } unitAlias && inspection.DeployedUnit is not null)
        {
            return GraphSceneLayout.BuildCatalogSynapseScene(
                new CreatorSynapseDefinition($"reaction:{unitAlias}", CreatorSynapseForm.Reaction, unitAlias, "Deployed behavior unit", 1, "Succeeded"),
                passPct);
        }
        return StateGraphView(CreatorGraph);
    }

    private static UnitStateSpaceSummary BuildSummary(
        string id, CSharpSourceScanner.StructuralScan scan, BehaviorCapabilities? capabilities)
    {
        var triggers = capabilities?.SubscribedSignals is { Length: > 0 } sigs ? sigs : scan.Triggers;
        var caps = capabilities?.ScopedContracts is { Length: > 0 } scoped ? scoped : scan.Capabilities;
        var commands = scan.Commands.Length > 0 ? scan.Commands : triggers.Select(static s => $"On<{s}>").ToArray();
        var rules = capabilities?.PersonOnlyCalls is { Length: > 0 } personOnly
            ? [.. scan.Rules.Concat(personOnly.Select(static p => $"person_only:{p}")).Distinct(StringComparer.Ordinal)]
            : scan.Rules;
        return new UnitStateSpaceSummary(id, scan.StateType, commands, rules, scan.Events) { Triggers = triggers, Capabilities = caps };
    }

    private static int ResolveDeployedPassPercent(DeployedSource deployed, string? failureSummary)
    {
        if (deployed.Status == DeployStatus.Failed) { return 0; }
        if (deployed.Status == DeployStatus.Staged) { return 75; }
        return !string.IsNullOrWhiteSpace(failureSummary) && !failureSummary.Contains("no recorded failures", StringComparison.OrdinalIgnoreCase) ? 50 : 100;
    }

    private static int ResolveSynapsePassPercent(CreatorSynapseDefinition syn)
    {
        if (string.Equals(syn.LastRun, "Failed", StringComparison.OrdinalIgnoreCase)) { return syn.Runs > 1 ? 50 : 0; }
        if (string.Equals(syn.LastRun, "Succeeded", StringComparison.OrdinalIgnoreCase)) { return 100; }
        return syn.Runs > 0 ? 75 : 100;
    }

    private static string BuildCardSubtitle(string alias, UnitStateSpaceSummary summary, StateGraph graph, int passPct)
        => summary.StateType is { Length: > 0 } st
            ? string.Create(CultureInfo.InvariantCulture, $"State: {st} · {summary.Commands.Count} transition(s) · {summary.Rules.Count} guard rule(s) · {passPct}% pass")
            : summary.Commands.Count > 0 || summary.Triggers.Count > 0
                ? string.Create(CultureInfo.InvariantCulture, $"Behavior: {alias} · {summary.Triggers.Count} trigger(s) · {summary.Commands.Count} reaction(s) · {passPct}% pass")
                : string.Create(CultureInfo.InvariantCulture, $"Creator Aggregate: {graph.States.Count} reachable state(s), {graph.AcceptedTransitions.Count} accepted / {graph.RejectedTransitions.Count} refused edge(s)");

    private static List<Node> BuildCardPills(UnitStateSpaceSummary summary, StateGraph graph, int passPct)
    {
        var pills = new List<Node>
        {
            StatusPill(passPct >= 100 && graph.IsHealthy ? StatusKind.Done : (passPct == 0 ? StatusKind.Error : StatusKind.Working),
                graph.IsHealthy ? string.Create(CultureInfo.InvariantCulture, $"Invariants Healthy · {passPct}%") : $"{graph.Violations.Count} Violation(s)"),
        };
        if (summary.Triggers.Count > 0) { pills.Add(StatusPill(StatusKind.Working, $"Triggers: {string.Join(", ", summary.Triggers)}")); }
        if (summary.Commands.Count > 0) { pills.Add(StatusPill(StatusKind.Idle, $"{summary.Commands.Count} Command(s)")); }
        if (summary.Rules.Count > 0) { pills.Add(StatusPill(StatusKind.NeedsYou, $"Rules: {string.Join(", ", summary.Rules)}")); }
        return pills;
    }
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
