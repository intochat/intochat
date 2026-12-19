using DigitalBrain;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.Trace;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Creator;

internal static partial class CreatorTraceQueries
{
    public static double? ComputeUnitPassRate(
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
            return !string.IsNullOrWhiteSpace(failureSummary)
                && !failureSummary.Contains("no recorded failures", StringComparison.OrdinalIgnoreCase)
                ? 0.5 : 1.0;
        }
        if (synapse is not null)
        {
            if (string.Equals(synapse.LastRun, "Failed", StringComparison.OrdinalIgnoreCase)) { return synapse.Runs > 1 ? 0.5 : 0.0; }
            if (string.Equals(synapse.LastRun, "Succeeded", StringComparison.OrdinalIgnoreCase)) { return 1.0; }
            return synapse.Runs > 0 ? 0.75 : 1.0;
        }
        return introspected is not null ? (introspected.IsHealthy ? 1.0 : 0.0) : null;
    }

    public static CreatorSynapseDefinition? FindSynapseDefinition(CreatorSynapseDefinition[] synapses, string id)
    {
        if (id.StartsWith(Selection.SynapsePrefix, StringComparison.Ordinal))
        {
            var synId = id[Selection.SynapsePrefix.Length..];
            return synapses.FirstOrDefault(s =>
                string.Equals(s.Id, synId, StringComparison.Ordinal) || string.Equals(s.Name, synId, StringComparison.Ordinal));
        }
        var alias = BrainGraph.AliasOf(id);
        return alias is null ? null : synapses.FirstOrDefault(s => string.Equals(s.Name, alias, StringComparison.Ordinal));
    }

    public static DeployedSource? FindDeployedUnit(DeployedSource[] deployedUnits, string alias)
        => deployedUnits.FirstOrDefault(u =>
            string.Equals(u.SourceKey, alias, StringComparison.Ordinal) || u.Aliases.Contains(alias, StringComparer.Ordinal));

    public static async Task<Inspection> EdgeAsync(CreatorServices services, string key)
    {
        if (BrainGraph.ParseEdge(key) is not { } edge)
        {
            return new Inspection(Selection.Edge, key) { Notice = "Not an edge of the graph." };
        }
        var alias = edge.Alias.Split('#')[0];
        if (services.DebuggerReads is not { } reads)
        {
            return new Inspection(Selection.Edge, key) { Alias = alias, Notice = "journal unavailable: debugger reads unavailable." };
        }
        try
        {
            var page = await reads.Signals(alias, edge.From == "*" ? null : edge.From, CreatorApp.EdgeSignals);
            return new Inspection(Selection.Edge, key)
            {
                Alias = alias,
                Signals = page.Entries,
                Hops = TraceFold.Fold(page.Entries),
                Notice = page.Entries.Length == 0 ? $"none in the last {IDebuggerReads.Window} signals" : null,
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Journal_read_is_optional(services.Log, error);
            return new Inspection(Selection.Edge, key) { Alias = alias, Notice = $"journal unavailable: {error.Message}" };
        }
    }

    public static async Task<Inspection> PulseAsync(CreatorServices services, string traceId)
    {
        if (services.TraceReader is not { } traceReader)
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
            Warn_Trace_reader_is_optional(services.Log, error);
            return new Inspection(Selection.Pulse, traceId) { Notice = $"trace reader unavailable: {error.Message}" };
        }
        var hops = TraceFold.Fold([.. entries.Take(CreatorApp.MaxHops)]);
        return new Inspection(Selection.Pulse, traceId)
        {
            Hops = hops,
            Notice = hops.Length == 0 ? $"no journal entries carry trace {traceId}" : null,
        };
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Journal read is optional.")]
    private static partial void Warn_Journal_read_is_optional(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Trace reader is optional.")]
    private static partial void Warn_Trace_reader_is_optional(ILogger logger, Exception exception);
}
