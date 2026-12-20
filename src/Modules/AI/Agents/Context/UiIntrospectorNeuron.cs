using System.Text;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.State;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Agents.Context;

[GenerateSerializer, Alias("ui.introspector.state")]
[ExportableState]
internal sealed partial record UiIntrospectorState
{
    [Id(0)] public long Revision { get; init; }
    [Id(2)] public UiStateGraphSnapshot[] StateGraphs { get; init; } = [];
}

[Neuron(IUiIntrospector.NeuronType, State = "ui-introspector")]
internal sealed partial class UiIntrospectorNeuron(
    ILogger<UiIntrospectorNeuron>? logger = null,
    IEnumerable<IStateGraphExplorer>? explorers = null)
    : Neuron<UiIntrospectorState>, IUiIntrospector
{
    private const int MaxStoredStateGraphs = 32;
    private const int MaxOpenScreens = 8;
    private const int MaxViewJsonChars = 4_000;
    private const int MaxSummaryNodes = 12;
    private const int MaxContextSummaryChars = 2_400;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<UiIntrospectorNeuron>.Instance;
    private readonly IStateGraphExplorer[] _explorers = explorers is null ? [] : [.. explorers];

    private NeuronId DirectoryId => new(Id.Brain, IScreenDirectory.TypeName, "main");

    public async Task<UiScreenSnapshot?> InspectScreen(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId) || !Implements<IScreenDirectory>(DirectoryId))
        {
            return null;
        }

        try
        {
            return Snapshot(await Get<IScreenDirectory>(DirectoryId).Read(appId.Trim()));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnReadingScreen(_logger, error);
            return null;
        }
    }

    public async Task<UiScreenSnapshot[]> InspectOpenScreens()
    {
        if (!Implements<IScreenDirectory>(DirectoryId))
        {
            return [];
        }

        ScreenSummary[] summaries;
        try
        {
            summaries = await Get<IScreenDirectory>(DirectoryId).List();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnListingScreens(_logger, error);
            return [];
        }

        var screens = new List<UiScreenSnapshot>();
        foreach (var summary in summaries.Where(s => s.OpenInWorkspace).OrderByDescending(s => s.Focused).ThenBy(s => s.AppId, StringComparer.Ordinal).Take(MaxOpenScreens))
        {
            if (await InspectScreen(summary.AppId) is { } screen)
            {
                screens.Add(screen);
            }
        }

        return [.. screens];
    }

    public async Task<UiStateGraphSnapshot> ExploreStateGraph(string stateOrScreenTypeName, int maxStates = 32)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateOrScreenTypeName);
        var targetName = stateOrScreenTypeName.Trim();
        var clampedMax = Math.Clamp(maxStates, 1, 128);
        var graph = TryExploreInjected(targetName, clampedMax);
        await Check("ExploreStateGraph", Decision.Rule("resolvable_state_or_screen_type", graph, static g => g is null, $"Could not resolve Aggregate state or AggregateScreen type '{stateOrScreenTypeName}'."));
        var snapshot = ToSnapshot(graph!);
        await UpsertStateGraphAsync(snapshot);
        return snapshot;
    }

    public async Task PublishStateGraph(UiStateGraphSnapshot graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentException.ThrowIfNullOrWhiteSpace(graph.Name);
        await UpsertStateGraphAsync(graph);
    }

    public Task<UiStateGraphSnapshot[]> ListStateGraphs() => Task.FromResult<UiStateGraphSnapshot[]>([.. State.StateGraphs]);

    public async Task<UiIntrospectionReport> SyncContext(string contextKey = IUiIntrospector.DefaultContextKey)
    {
        var normalizedKey = string.IsNullOrWhiteSpace(contextKey) ? IUiIntrospector.DefaultContextKey : StripBrainPrefix(contextKey.Trim());
        var screens = await InspectOpenScreens();
        var graphs = State.StateGraphs;
        var summary = BuildContextSummary(screens, graphs);
        var contextNeuron = Get<IAgentContext>(new NeuronId(Id.Brain, "agent-context", normalizedKey));
        await contextNeuron.Upsert(new ContextEntry("ui.introspector", summary, [typeof(IUiIntrospector).FullName!]));
        var next = State with { Revision = State.Revision + 1 };
        await Save(next, new UiIntrospectorSynced(Id.FullKey(), next.Revision, screens.Length, graphs.Length));
        return new UiIntrospectionReport { Revision = next.Revision, Screens = screens, StateGraphs = [.. graphs], ContextSummary = summary };
    }

    private async Task UpsertStateGraphAsync(UiStateGraphSnapshot snapshot)
    {
        var updated = State.StateGraphs.Where(g => !string.Equals(g.Name, snapshot.Name, StringComparison.OrdinalIgnoreCase)).Append(snapshot).TakeLast(MaxStoredStateGraphs).ToArray();
        var next = State with { Revision = State.Revision + 1, StateGraphs = updated };
        await Save(next, new UiIntrospectorSynced(Id.FullKey(), next.Revision, 0, next.StateGraphs.Length));
    }

    private StateGraph? TryExploreInjected(string targetName, int maxStates)
    {
        foreach (var explorer in _explorers)
        {
            if (explorer.Explore(targetName, maxStates) is { } graph)
            {
                return graph;
            }
        }

        return null;
    }

    private string StripBrainPrefix(string key)
    {
        var prefix = Id.Brain.Value + "/";
        return key.StartsWith(prefix, StringComparison.Ordinal) ? key[prefix.Length..] : key;
    }

    private static UiScreenSnapshot? Snapshot(ScreenSnapshot? screen)
    {
        if (screen is null)
        {
            return null;
        }

        var nodes = screen.Controls.Select(c => new UiScreenNode(c.Key, c.Kind, c.Label, c.Value)).ToArray();
        var viewJson = screen.View is null ? "" : Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(screen.View, typeof(View)));
        return new UiScreenSnapshot
        {
            AppId = screen.AppId,
            Title = screen.Title,
            Kind = screen.Kind,
            Generation = screen.Generation,
            Nodes = nodes,
            ViewJson = viewJson.Length <= MaxViewJsonChars ? viewJson : viewJson[..MaxViewJsonChars] + "...",
            Summary = Summarize(nodes),
        };
    }

    private static string Summarize(UiScreenNode[] nodes)
    {
        if (nodes.Length == 0)
        {
            return "no keyed nodes";
        }

        var parts = nodes.Take(MaxSummaryNodes).Select(n => n.Value is null
            ? $"{n.Key}={n.Kind} \"{n.Label}\""
            : $"{n.Key}={n.Kind} \"{n.Label}\" value=\"{(n.Value.Length <= 32 ? n.Value : n.Value[..29] + "...")}\"");
        return string.Join("; ", parts) + (nodes.Length > MaxSummaryNodes ? $"; +{nodes.Length - MaxSummaryNodes} more" : "");
    }

    private static UiStateGraphSnapshot ToSnapshot(StateGraph graph) => new()
    {
        Name = graph.Name,
        TypeName = graph.TypeName,
        IsHealthy = graph.IsHealthy,
        Truncated = graph.Truncated,
        States = graph.States.Select(static s => new UiStateGraphNode(s.Id, s.Depth, s.Label)).ToArray(),
        Transitions = graph.Transitions.Select(static t => new UiStateGraphEdge
        {
            FromId = t.FromId,
            ToId = t.ToId,
            Command = t.Command,
            Accepted = t.Accepted,
            Signals = [.. t.Signals],
            BrokenRules = [.. t.BrokenRules],
            Messages = [.. t.Messages],
        }).ToArray(),
        Violations = graph.Violations.Select(static v => $"[{v.StateId}] {v.Kind} '{v.Name}': {v.Message}").ToArray(),
        Dot = graph.ToDot(),
    };

    private static string BuildContextSummary(UiScreenSnapshot[] screens, UiStateGraphSnapshot[] graphs)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[Live UI Introspection]").Append("Open screens (").Append(screens.Length).AppendLine("):");
        foreach (var screen in screens)
        {
            sb.Append("- ").Append(screen.AppId).Append(" \"").Append(screen.Title).Append("\" (").Append(screen.Kind)
                .Append(", generation ").Append(screen.Generation).Append("): ").AppendLine(screen.Summary);
        }

        AppendGraphSummary(sb, graphs);
        var full = sb.ToString().TrimEnd();
        return full.Length <= MaxContextSummaryChars ? full : full[..(MaxContextSummaryChars - 3)] + "...";
    }

    private static void AppendGraphSummary(StringBuilder sb, UiStateGraphSnapshot[] graphs)
    {
        if (graphs.Length == 0)
        {
            return;
        }

        sb.AppendLine("Accordant StateGraphs:");
        foreach (var g in graphs.Take(8))
        {
            var accepted = g.Transitions.Count(t => t.Accepted);
            sb.Append("- ").Append(g.Name).Append(": ").Append(g.States.Length).Append(" state(s), ")
                .Append(accepted).Append(" accepted / ").Append(g.Transitions.Length - accepted).Append(" guarded transition(s), ")
                .AppendLine(g.IsHealthy ? "healthy" : $"{g.Violations.Length} violation(s)");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading a screen through the screen directory")]
    private static partial void WarnReadingScreen(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "listing screens through the screen directory")]
    private static partial void WarnListingScreens(ILogger logger, Exception exception);
}
