using DigitalBrain;
using DigitalBrain.Units;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Trace;
using Microsoft.Extensions.Logging;
using AppRef = IntoChat.OS.Host.Primitives.AppRef;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Stateless topology, trace, and node inspection collaborator for <see cref="CreatorApp"/>.
/// </summary>
internal static partial class CreatorInspectionDomain
{
    internal sealed partial record Context(
        IDebuggerReads? DebuggerReads,
        ITraceReader? TraceReader,
        IUiIntrospector? UiIntrospector,
        IBehaviorHost? BehaviorHost,
        Func<string, IApp?> AppByKey,
        Func<BrainId> BrainIdOf,
        Func<string> TryBrainIdValue,
        BrainTopology Topology,
        CreatorSynapseDefinition[] Synapses,
        DeployedSource[] DeployedUnits,
        CreatorWorkspaceState State,
        ILogger Log);

    public static async Task<Inspection> InspectSelectionAsync(Context ctx, IReadOnlyList<TraceHop> activeTimelineHops)
    {
        var inspection = ctx.State.Selected switch
        {
            null => Inspection.None,
            { Kind: Selection.Pulse } pulse => await PulseAsync(ctx, pulse.Id),
            { Kind: Selection.Edge } edge => await EdgeAsync(ctx, edge.Id),
            { } node => await NodeAsync(ctx, node.Id),
        };

        if (inspection.Hops.Length == 0 && activeTimelineHops.Count > 0)
        {
            inspection = inspection with { Hops = [.. activeTimelineHops] };
        }

        return inspection;
    }

    public static async Task<Dictionary<string, string>> FilesAsync(Context ctx, string alias)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        if (CreatorSkillsDomain.FindBehavior(ctx.State, alias) is { Origin: not "mounted" } behavior)
        {
            if (!string.IsNullOrWhiteSpace(behavior.CSharpSource))
            {
                files[behavior.FileName] = behavior.CSharpSource;
            }
            if (!string.IsNullOrWhiteSpace(behavior.FeatureText))
            {
                files[behavior.FeatureFileName] = behavior.FeatureText;
            }
        }

        if (files.Count == 0 && ctx.BehaviorHost is { } behaviorHost)
        {
            try
            {
                var mounted = (await behaviorHost.ListMounted())
                    .FirstOrDefault(m => string.Equals(m.ScriptId, alias, StringComparison.Ordinal));
                if (mounted is { CSharpSource: { Length: > 0 } csharpSource } && !string.IsNullOrWhiteSpace(csharpSource))
                {
                    var fileName = alias.Contains('/', StringComparison.Ordinal)
                        ? alias[(alias.LastIndexOf('/') + 1)..] + ".cs"
                        : $"{alias}.cs";
                    files[fileName] = csharpSource;
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_Mounted_behavior_lookup_is_optional(ctx.Log, error);
            }
        }

        if (files.Count == 0 && !string.IsNullOrWhiteSpace(ctx.TryBrainIdValue()) && AppRef.TryOf(ctx.BrainIdOf(), alias, out var appRef))
        {
            try
            {
                if (ctx.AppByKey(appRef.Key) is { } app)
                {
                    var exported = await app.Export();
                    if (exported?.Files is { Count: > 0 })
                    {
                        foreach (var (path, text) in exported.Files)
                        {
                            files[path] = text;
                        }
                    }
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_Export_fallback_for_installed_app_bu(ctx.Log, error);
            }
        }

        if (files.Count == 0 && CreatorSkillsDomain.FindBehavior(ctx.State, alias) is { } mountedFallback && !string.IsNullOrWhiteSpace(mountedFallback.CSharpSource))
        {
            files[mountedFallback.FileName] = mountedFallback.CSharpSource;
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
                FindSynapseDefinition(synapses, selection.Id) is not null
                || (UnitAlias(selection.Id) is { } synAlias && FindDeployedUnit(deployedUnits, synAlias) is not null),
            _ => topology.Nodes.Any(n => n.Id == selection.Id)
                || (UnitAlias(selection.Id) is { } unitAlias
                    && (FindDeployedUnit(deployedUnits, unitAlias) is not null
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
            if (colon > 0 && colon + 1 < body.Length)
            {
                var formPrefix = body[..colon];
                if (formPrefix is "reaction" or "app" or "flow" or "workflow" or "agent" or "codeblock")
                {
                    return body[(colon + 1)..];
                }
            }

            return body.Length > 0 ? body : null;
        }

        return BrainGraph.AliasOf(id);
    }

    private static async Task<Inspection> NodeAsync(Context ctx, string id)
    {
        var matchedSynapse = FindSynapseDefinition(ctx.Synapses, id);
        var alias = UnitAlias(id) ?? matchedSynapse?.Name;
        if (alias is null)
        {
            var isApp = AppRef.TryParse(id, out var compiledApp);
            var appGraph = isApp ? await TryExploreGraphAsync(ctx, $"app.{compiledApp.Name}") : null;
            return new Inspection(Selection.Node, id)
            {
                Notice = isApp ? "A compiled app." : "A kernel neuron.",
                IntrospectedGraph = appGraph,
                ScenarioPassRate = appGraph is null ? null : (appGraph.IsHealthy ? 1.0 : 0.0),
            };
        }

        var isSynapseSelection = id.StartsWith(Selection.SynapsePrefix, StringComparison.Ordinal);
        var isWorkflowOrFlowOnly = matchedSynapse?.Form is CreatorSynapseForm.Workflow
            or CreatorSynapseForm.Flow;

        string? state = null, view = null, notice = null;
        if (!id.StartsWith("draft:", StringComparison.Ordinal) && !isWorkflowOrFlowOnly)
        {
            if (ctx.DebuggerReads is { } reads)
            {
                try
                {
                    state = await reads.State(alias);
                    view = await reads.View(alias);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Warn_State_read_is_optional(ctx.Log, error);
                    if (!isSynapseSelection)
                    {
                        notice = $"state unavailable: {error.Message}";
                    }
                }
            }
            else if (!isSynapseSelection)
            {
                notice = "state unavailable: debugger reads unavailable.";
            }
        }

        var deployed = FindDeployedUnit(ctx.DeployedUnits, alias);
        var files = await FilesAsync(ctx, alias);
        if (files.Count == 0 && deployed is not null && !string.Equals(deployed.SourceKey, alias, StringComparison.Ordinal))
        {
            files = await FilesAsync(ctx, deployed.SourceKey);
        }

        string? failureSummary = null;
        try
        {
            if (ctx.BehaviorHost is { } host)
            {
                var mounted = await host.ListMounted();
                var match = Array.Find(mounted, m => string.Equals(m.ScriptId, alias, StringComparison.Ordinal));
                failureSummary = match?.LastError is { Length: > 0 } err ? err : $"{alias} has no recorded failures.";
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Failure_summary_read_is_optional(ctx.Log, error);
        }

        var introspected = files.Count == 0 ? await TryExploreGraphAsync(ctx, alias) : null;
        var passRate = CreatorStateSpaceInspector.ComputeTranscriptPassRate(ctx.State.Transcript)
            ?? ComputeUnitPassRate(deployed, matchedSynapse, failureSummary, introspected, id.StartsWith("draft:", StringComparison.Ordinal));

        return new Inspection(Selection.Node, id)
        {
            Alias = alias,
            State = state,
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

    private static async Task<UiStateGraphSnapshot?> TryExploreGraphAsync(Context ctx, string targetName)
    {
        try
        {
            if (ctx.UiIntrospector is { } introspector)
            {
                var snapshot = await introspector.ExploreStateGraph(targetName, maxStates: 24);
                return snapshot is { States.Length: > 0 } ? snapshot : null;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Optional_IUiIntrospector_state_graph(ctx.Log, error, targetName);
        }

        return null;
    }

    private static double? ComputeUnitPassRate(
        DeployedSource? deployed,
        CreatorSynapseDefinition? synapse,
        string? failureSummary,
        UiStateGraphSnapshot? introspected,
        bool isDraft)
    {
        if (isDraft) { return 0.5; }
        if (deployed is not null)
        {
            if (deployed.Status == DeployStatus.Failed) { return 0.0; }
            if (deployed.Status == DeployStatus.Staged) { return 0.75; }
            if (!string.IsNullOrWhiteSpace(failureSummary)
                && !failureSummary.Contains("no recorded failures", StringComparison.OrdinalIgnoreCase))
            {
                return 0.5;
            }

            return 1.0;
        }

        if (synapse is not null)
        {
            if (string.Equals(synapse.LastRun, "Failed", StringComparison.OrdinalIgnoreCase))
            {
                return synapse.Runs > 1 ? 0.5 : 0.0;
            }

            if (string.Equals(synapse.LastRun, "Succeeded", StringComparison.OrdinalIgnoreCase))
            {
                return 1.0;
            }

            return synapse.Runs > 0 ? 0.75 : 1.0;
        }

        if (introspected is not null)
        {
            return introspected.IsHealthy ? 1.0 : 0.0;
        }

        return null;
    }

    private static CreatorSynapseDefinition? FindSynapseDefinition(CreatorSynapseDefinition[] synapses, string id)
    {
        if (id.StartsWith(Selection.SynapsePrefix, StringComparison.Ordinal))
        {
            var synId = id[Selection.SynapsePrefix.Length..];
            return synapses.FirstOrDefault(s =>
                string.Equals(s.Id, synId, StringComparison.Ordinal)
                || string.Equals(s.Name, synId, StringComparison.Ordinal));
        }

        var alias = BrainGraph.AliasOf(id);
        return alias is null
            ? null
            : synapses.FirstOrDefault(s => string.Equals(s.Name, alias, StringComparison.Ordinal));
    }

    private static DeployedSource? FindDeployedUnit(DeployedSource[] deployedUnits, string alias)
        => deployedUnits.FirstOrDefault(u =>
            string.Equals(u.SourceKey, alias, StringComparison.Ordinal)
            || u.Aliases.Contains(alias, StringComparer.Ordinal));

    private static async Task<Inspection> EdgeAsync(Context ctx, string key)
    {
        if (BrainGraph.ParseEdge(key) is not { } edge)
        {
            return new Inspection(Selection.Edge, key) { Notice = "Not an edge of the graph." };
        }

        var alias = edge.Alias.Split('#')[0];
        if (ctx.DebuggerReads is not { } reads)
        {
            return new Inspection(Selection.Edge, key) { Alias = alias, Notice = "journal unavailable: debugger reads unavailable." };
        }

        try
        {
            var page = await reads.Signals(alias, edge.From == "*" ? null : edge.From, CreatorApp.EdgeSignals);
            var edgeHops = TraceFold.Fold(page.Entries);
            return new Inspection(Selection.Edge, key)
            {
                Alias = alias,
                Signals = page.Entries,
                Hops = edgeHops,
                Notice = page.Entries.Length == 0 ? $"none in the last {IDebuggerReads.Window} signals" : null,
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Journal_read_is_optional(ctx.Log, error);
            return new Inspection(Selection.Edge, key) { Alias = alias, Notice = $"journal unavailable: {error.Message}" };
        }
    }

    private static async Task<Inspection> PulseAsync(Context ctx, string traceId)
    {
        if (ctx.TraceReader is not { } traceReader)
        {
            return new Inspection(Selection.Pulse, traceId) { Notice = "trace reader unavailable." };
        }

        var entries = new List<TraceEntry>();
        try
        {
            long since = 0;
            while (entries.Count < CreatorApp.MaxHops)
            {
                var page = await traceReader.ReadTrace(traceId, since, DigitalBrain.Kernel.SignalPage.MaxLimit);
                entries.AddRange(page.Entries);
                if (page.Entries.Length < DigitalBrain.Kernel.SignalPage.MaxLimit) { break; }
                since = page.Entries[^1].Sequence;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Trace_reader_is_optional(ctx.Log, error);
            return new Inspection(Selection.Pulse, traceId) { Notice = $"trace reader unavailable: {error.Message}" };
        }

        var hops = TraceFold.Fold([.. entries.Take(CreatorApp.MaxHops)]);
        return new Inspection(Selection.Pulse, traceId)
        {
            Hops = hops,
            Notice = hops.Length == 0 ? $"no journal entries carry trace {traceId}" : null,
        };
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "message")]
    private static partial void Warn_message(ILogger logger, Exception exception);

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
    [LoggerMessage(Level = LogLevel.Warning, Message = "Journal read is optional.")]
    private static partial void Warn_Journal_read_is_optional(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Trace reader is optional.")]
    private static partial void Warn_Trace_reader_is_optional(ILogger logger, Exception exception);
}
