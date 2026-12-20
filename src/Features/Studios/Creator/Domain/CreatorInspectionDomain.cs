using DigitalBrain;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Debugger;
using Microsoft.Extensions.Logging;
using AppRef = IntoChat.OS.Host.Primitives.AppRef;

namespace IntoChat.OS.Apps.Creator;

internal static partial class CreatorInspectionDomain
{
    public static async Task<Inspection> InspectSelectionAsync(
        CreatorServices services,
        CreatorWorkspaceState state,
        IReadOnlyList<TraceHop> activeTimelineHops)
    {
        var inspection = state.Selected switch
        {
            null => Inspection.None,
            { Kind: Selection.Pulse } pulse => await CreatorTraceQueries.PulseAsync(services, pulse.Id),
            { Kind: Selection.Edge } edge => await CreatorTraceQueries.EdgeAsync(services, edge.Id),
            { } node => await NodeAsync(services, state, node.Id),
        };

        if (inspection.Hops.Length == 0 && activeTimelineHops.Count > 0)
        {
            inspection = inspection with { Hops = [.. activeTimelineHops] };
        }
        return inspection;
    }

    public static async Task<Dictionary<string, string>> FilesAsync(
        CreatorServices services,
        CreatorWorkspaceState state,
        string alias)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        AddLocalBehaviorFiles(state, alias, files);
        if (files.Count == 0) { await TryReadMountedSourceAsync(services, alias, files); }
        if (files.Count == 0) { await TryExportInstalledAppAsync(services, alias, files); }
        if (files.Count == 0 && CreatorSkillsDomain.FindBehavior(state, alias) is { CSharpSource: { Length: > 0 } cs } fb)
        {
            files[fb.FileName] = cs;
        }
        return files;
    }

    public static bool Known(
        BrainTopology topology,
        CreatorSynapseDefinition[] synapses,
        DeployedSource[] deployedUnits,
        Selection selection) => selection.Kind switch
        {
            Selection.Pulse => true,
            Selection.Edge => topology.Edges.Any(e => BrainGraph.EdgeKey(e.SourceId, e.TargetId, BrainGraph.EdgeLabel(e.SignalType, e.Kind)) == selection.Id),
            _ when selection.Id.StartsWith("draft:", StringComparison.Ordinal) => false,
            _ when selection.Id.StartsWith(Selection.SynapsePrefix, StringComparison.Ordinal) =>
                CreatorTraceQueries.FindSynapseDefinition(synapses, selection.Id) is not null
                || (UnitAlias(selection.Id) is { } synAlias && CreatorTraceQueries.FindDeployedUnit(deployedUnits, synAlias) is not null),
            _ => topology.Nodes.Any(n => n.Id == selection.Id)
                || (UnitAlias(selection.Id) is { } unitAlias
                    && (CreatorTraceQueries.FindDeployedUnit(deployedUnits, unitAlias) is not null
                        || synapses.Any(s => string.Equals(s.Name, unitAlias, StringComparison.Ordinal)))),
        };

    public static string? UnitAlias(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) { return null; }
        if (id.StartsWith("draft:", StringComparison.Ordinal)) { return id["draft:".Length..]; }
        if (id.StartsWith(Selection.SynapsePrefix, StringComparison.Ordinal))
        {
            var body = id[Selection.SynapsePrefix.Length..];
            var colon = body.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && colon + 1 < body.Length && body[..colon] is "reaction" or "app" or "flow" or "workflow" or "agent" or "codeblock")
            {
                return body[(colon + 1)..];
            }
            return body.Length > 0 ? body : null;
        }
        return BrainGraph.AliasOf(id);
    }

    private static async Task<Inspection> NodeAsync(CreatorServices services, CreatorWorkspaceState state, string id)
    {
        var matchedSynapse = CreatorTraceQueries.FindSynapseDefinition(state.ProjectedSynapses, id);
        var alias = UnitAlias(id) ?? matchedSynapse?.Name;
        if (alias is null)
        {
            var isApp = AppRef.TryParse(id, out var compiledApp);
            var appGraph = isApp ? await TryExploreGraphAsync(services, $"app.{compiledApp.Name}") : null;
            return new Inspection(Selection.Node, id)
            {
                Notice = isApp ? "A compiled app." : "A kernel neuron.",
                IntrospectedGraph = appGraph,
                ScenarioPassRate = appGraph is null ? null : (appGraph.IsHealthy ? 1.0 : 0.0),
            };
        }
        return await BuildAliasedNodeInspectionAsync(services, state, id, alias, matchedSynapse);
    }

    private static async Task<Inspection> BuildAliasedNodeInspectionAsync(
        CreatorServices services, CreatorWorkspaceState state, string id, string alias, CreatorSynapseDefinition? matchedSynapse)
    {
        var (runtimeState, view, notice) = await ReadRuntimeNodeSnapshotAsync(services, id, alias, matchedSynapse);
        var deployed = CreatorTraceQueries.FindDeployedUnit(state.ProjectedDeployedUnits, alias);
        var files = await FilesAsync(services, state, alias);
        if (files.Count == 0 && deployed is not null && !string.Equals(deployed.SourceKey, alias, StringComparison.Ordinal))
        {
            files = await FilesAsync(services, state, deployed.SourceKey);
        }
        var failureSummary = await ReadMountedFailureSummaryAsync(services, alias);
        var introspected = files.Count == 0 ? await TryExploreGraphAsync(services, alias) : null;
        var passRate = CreatorStateSpaceInspector.ComputeTranscriptPassRate(state.Transcript)
            ?? CreatorTraceQueries.ComputeUnitPassRate(deployed, matchedSynapse, failureSummary, introspected, id.StartsWith("draft:", StringComparison.Ordinal));
        return new Inspection(Selection.Node, id)
        {
            Alias = alias,
            State = runtimeState,
            View = view,
            Files = Inspection.FilesOf(files),
            Notice = notice,
            Synapse = matchedSynapse,
            DeployedUnit = deployed,
            IntrospectedGraph = introspected,
            ScenarioPassRate = passRate,
            FailureSummary = failureSummary,
        };
    }

    private static async Task<(string? State, string? View, string? Notice)> ReadRuntimeNodeSnapshotAsync(
        CreatorServices services, string id, string alias, CreatorSynapseDefinition? matchedSynapse)
    {
        var isSynapseSelection = id.StartsWith(Selection.SynapsePrefix, StringComparison.Ordinal);
        var isFlow = matchedSynapse?.Form is CreatorSynapseForm.Workflow or CreatorSynapseForm.Flow;
        if (id.StartsWith("draft:", StringComparison.Ordinal) || isFlow) { return (null, null, null); }
        if (services.DebuggerReads is not { } reads)
        {
            return (null, null, isSynapseSelection ? null : "state unavailable: debugger reads unavailable.");
        }
        try
        {
            return (await reads.State(alias), await reads.View(alias), null);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_State_read_is_optional(services.Log, error);
            return (null, null, isSynapseSelection ? null : $"state unavailable: {error.Message}");
        }
    }

    private static async Task<string?> ReadMountedFailureSummaryAsync(CreatorServices services, string alias)
    {
        if (services.BehaviorHost is not { } host) { return null; }
        try
        {
            var mounted = await host.ListMounted();
            var match = Array.Find(mounted, m => string.Equals(m.ScriptId, alias, StringComparison.Ordinal));
            return match?.LastError is { Length: > 0 } err ? err : $"{alias} has no recorded failures.";
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Failure_summary_read_is_optional(services.Log, error);
            return null;
        }
    }

    private static void AddLocalBehaviorFiles(CreatorWorkspaceState state, string alias, Dictionary<string, string> files)
    {
        if (CreatorSkillsDomain.FindBehavior(state, alias) is not { Origin: not "mounted" } behavior) { return; }
        if (!string.IsNullOrWhiteSpace(behavior.CSharpSource)) { files[behavior.FileName] = behavior.CSharpSource; }
        if (!string.IsNullOrWhiteSpace(behavior.FeatureText)) { files[behavior.FeatureFileName] = behavior.FeatureText; }
    }

    private static async Task TryReadMountedSourceAsync(CreatorServices services, string alias, Dictionary<string, string> files)
    {
        if (services.BehaviorHost is not { } behaviorHost) { return; }
        try
        {
            var mounted = (await behaviorHost.ListMounted()).FirstOrDefault(m => string.Equals(m.ScriptId, alias, StringComparison.Ordinal));
            if (mounted is { CSharpSource: { Length: > 0 } csharpSource } && !string.IsNullOrWhiteSpace(csharpSource))
            {
                var fileName = alias.Contains('/', StringComparison.Ordinal) ? alias[(alias.LastIndexOf('/') + 1)..] + ".cs" : $"{alias}.cs";
                files[fileName] = csharpSource;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Mounted_behavior_lookup_is_optional(services.Log, error);
        }
    }

    private static async Task TryExportInstalledAppAsync(CreatorServices services, string alias, Dictionary<string, string> files)
    {
        if (string.IsNullOrWhiteSpace(services.BrainIdValue()) || !AppRef.TryOf(services.BrainIdOf(), alias, out var appRef)) { return; }
        try
        {
            if (services.AppByKey(appRef.Key) is { } app && await app.Export() is { Files.Count: > 0 } exported)
            {
                foreach (var (path, text) in exported.Files) { files[path] = text; }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Export_fallback_for_installed_app_bu(services.Log, error);
        }
    }

    private static async Task<UiStateGraphSnapshot?> TryExploreGraphAsync(CreatorServices services, string targetName)
    {
        if (services.UiIntrospector is not { } introspector) { return null; }
        try
        {
            var snapshot = await introspector.ExploreStateGraph(targetName, maxStates: 24);
            return snapshot is { States.Length: > 0 } ? snapshot : null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Optional_IUiIntrospector_state_graph(services.Log, error, targetName);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mounted behavior lookup is optional.")]
    private static partial void Warn_Mounted_behavior_lookup_is_optional(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Export fallback for installed app bundle failed.")]
    private static partial void Warn_Export_fallback_for_installed_app_bu(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "State read is optional.")]
    private static partial void Warn_State_read_is_optional(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failure summary read is optional.")]
    private static partial void Warn_Failure_summary_read_is_optional(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional IUiIntrospector state graph exploration skipped for {targetName}.")]
    private static partial void Warn_Optional_IUiIntrospector_state_graph(ILogger logger, Exception exception, string targetName);
}
