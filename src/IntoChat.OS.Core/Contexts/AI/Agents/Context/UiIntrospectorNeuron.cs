using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.State;
using DigitalBrain.UI;
using IntoChat.Aspire.Screens;
using IntoChat.Markdraw;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Apps.DevUI;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Agents.Context;

// Revision and StateGraphs only. A store written by the kind+key introspector also holds "trackedNeurons"; it is ignored on load
// and dropped by the next save.
[GenerateSerializer, Alias("ui.introspector.state")]
[ExportableState]
internal sealed partial record UiIntrospectorState
{
    [Id(0)] public long Revision { get; init; }
    [Id(2)] public UiStateGraphSnapshot[] StateGraphs { get; init; } = [];
}

// Reads screens only through the brain's screen directory, which draws each child in place under its child key path; a brain without
// one shows no screens.
[Neuron(IUiIntrospector.NeuronType, State = "ui-introspector")]
internal sealed partial class UiIntrospectorNeuron(
    ILogger<UiIntrospectorNeuron>? logger = null,
    IEnumerable<IStateGraphExplorer>? explorers = null)
    : Neuron<UiIntrospectorState>, IUiIntrospector
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<UiIntrospectorNeuron>.Instance;
    private readonly IStateGraphExplorer[] _explorers = explorers is null ? [] : [.. explorers];
    private const int MaxStoredStateGraphs = 32;
    private const int MaxOpenScreens = 8;
    private const int MaxViewJsonChars = 4_000;
    private const int MaxSummaryNodes = 12;
    private const int MaxContextSummaryChars = 2_400;

    private NeuronId DirectoryId => new(Id.Brain, IScreenDirectory.TypeName, "main");

    public async Task<UiScreenSnapshot?> InspectScreen(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId) || !Implements<IScreenDirectory>(DirectoryId))
        {
            return null;
        }

        try
        {
            return Snapshot(await Get<IScreenDirectory>(DirectoryId).Read(appId.Trim()).ConfigureAwait(true));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_reading_a_screen_through_the_screen_(_logger, error);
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
            summaries = await Get<IScreenDirectory>(DirectoryId).List().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_listing_screens_through_the_screen_d(_logger, error);
            return [];
        }

        var screens = new List<UiScreenSnapshot>();
        var open = summaries
            .Where(s => s.OpenInWorkspace)
            .OrderByDescending(s => s.Focused)
            .ThenBy(s => s.AppId, StringComparer.Ordinal)
            .Take(MaxOpenScreens);
        foreach (var summary in open)
        {
            if (await InspectScreen(summary.AppId).ConfigureAwait(true) is { } screen)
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
        var graph = TryExploreInjected(targetName, clampedMax) ?? TryExploreBuiltin(targetName, clampedMax);
        await Check(
            "ExploreStateGraph",
            Decision.Rule(
                "resolvable_state_or_screen_type",
                graph,
                static g => g is null,
                $"Could not resolve Aggregate state or AggregateScreen type '{stateOrScreenTypeName}'."));

        var snapshot = ToSnapshot(graph!);
        await UpsertStateGraphAsync(snapshot).ConfigureAwait(true);
        return snapshot;
    }

    public async Task PublishStateGraph(UiStateGraphSnapshot graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentException.ThrowIfNullOrWhiteSpace(graph.Name);
        await UpsertStateGraphAsync(graph).ConfigureAwait(true);
    }

    public Task<UiStateGraphSnapshot[]> ListStateGraphs()
        => Task.FromResult<UiStateGraphSnapshot[]>([.. State.StateGraphs]);

    public async Task<UiIntrospectionReport> SyncContext(string contextKey = IUiIntrospector.DefaultContextKey)
    {
        var normalizedContextKey = string.IsNullOrWhiteSpace(contextKey)
            ? IUiIntrospector.DefaultContextKey
            : StripBrainPrefix(contextKey.Trim());
        var screens = await InspectOpenScreens().ConfigureAwait(true);
        var graphs = State.StateGraphs;
        var summary = BuildContextSummary(screens, graphs);

        var contextNeuron = Get<IAgentContext>(new NeuronId(Id.Brain, "agent-context", normalizedContextKey));
        await contextNeuron.Upsert(new ContextEntry("ui.introspector", summary, [typeof(IUiIntrospector).FullName!])).ConfigureAwait(true);

        var next = State with { Revision = State.Revision + 1 };
        await Save(next, new UiIntrospectorSynced(Id.FullKey(), next.Revision, screens.Length, graphs.Length)).ConfigureAwait(true);

        return new UiIntrospectionReport
        {
            Revision = next.Revision,
            Screens = screens,
            StateGraphs = [.. graphs],
            ContextSummary = summary,
        };
    }

    private async Task UpsertStateGraphAsync(UiStateGraphSnapshot snapshot)
    {
        var updated = State.StateGraphs
            .Where(g => !string.Equals(g.Name, snapshot.Name, StringComparison.OrdinalIgnoreCase))
            .Append(snapshot)
            .TakeLast(MaxStoredStateGraphs)
            .ToArray();

        var next = State with { Revision = State.Revision + 1, StateGraphs = updated };
        await Save(next, new UiIntrospectorSynced(Id.FullKey(), next.Revision, 0, next.StateGraphs.Length)).ConfigureAwait(true);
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
        var more = nodes.Length > MaxSummaryNodes ? $"; +{nodes.Length - MaxSummaryNodes} more" : "";
        return string.Join("; ", parts) + more;
    }

    private string StripBrainPrefix(string key)
    {
        var prefix = Id.Brain.Value + "/";
        return key.StartsWith(prefix, StringComparison.Ordinal) ? key[prefix.Length..] : key;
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

    private static StateGraph? TryExploreBuiltin(string targetName, int maxStates)
    {
        if (MatchesType(targetName, typeof(DevUiAppState), typeof(DevUiApp)))
        {
            return UnfoldDevUi(maxStates);
        }

        if (MatchesType(targetName, typeof(MarkdrawAppState), typeof(MarkdrawApp)))
        {
            return UnfoldMarkdraw(maxStates);
        }

        if (MatchesType(targetName, typeof(AspireAppState), typeof(AspireApp)))
        {
            return UnfoldAspire(maxStates);
        }

        if (MatchesType(targetName, typeof(CreatorWorkspaceState), typeof(CreatorApp)))
        {
            return CreatorStateSpaceInspector.CreatorGraph;
        }

        return null;
    }

    private static bool MatchesType(string targetName, Type stateType, Type screenType)
        => string.Equals(targetName, stateType.FullName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetName, stateType.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetName, screenType.FullName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetName, screenType.Name, StringComparison.OrdinalIgnoreCase);

    private static StateGraph UnfoldDevUi(int maxStates) => UnfoldTyped(
        nameof(DevUiAppState),
        typeof(DevUiAppState).FullName!,
        new DevUiAppState(),
        maxStates,
        static s => $"{s.Section}|{s.DashboardBase}|{s.GrainFilter}|{s.ReloadRevision}|{s.NavigationLocked}",
        static s => s.Status,
        static s =>
        [
            ("SelectSection(\"runtime\")", s.SelectSection("runtime")),
            ("SelectSection(\"overview\")", s.SelectSection("overview")),
            ("SelectSection(\"grains\")", s.SelectSection("grains")),
            ("SelectSection(\"silos\")", s.SelectSection("silos")),
            ("SelectSection(\"reminders\")", s.SelectSection("reminders")),
            ("SelectSection(\"invalid-tab\")", s.SelectSection("invalid-tab")),
            ("FilterByGrain(\"AgentNeuron\")", s.FilterByGrain("AgentNeuron")),
            ("FilterByGrain(\"bad/grain?filter\")", s.FilterByGrain("bad/grain?filter")),
            ("ClearGrainFilter()", s.ClearGrainFilter()),
            ("Reload()", s.Reload()),
        ],
        static s => s.ValidDashboardBaseInvariant && s.ValidSectionInvariant && s.ValidGrainFilterInvariant && s.BoundedReloadInvariant && s.ValidTransitionInvariant);

    private static StateGraph UnfoldMarkdraw(int maxStates) => UnfoldTyped(
        nameof(MarkdrawAppState),
        typeof(MarkdrawAppState).FullName!,
        new MarkdrawAppState(),
        maxStates,
        static s => $"{s.ActiveDocument}|{s.ActiveTool}|{s.ZoomPercent}|{s.ActiveLayer}|{s.Revision}",
        static s => $"{s.ActiveTool} {s.ZoomPercent}% L{s.ActiveLayer}",
        static s =>
        [
            ("SelectTool(\"select\")", s.SelectTool("select")),
            ("SelectTool(\"rect\")", s.SelectTool("rect")),
            ("SelectTool(\"diamond\")", s.SelectTool("diamond")),
            ("SelectTool(\"arrow\")", s.SelectTool("arrow")),
            ("SelectTool(\"laser-invalid\")", s.SelectTool("laser-invalid")),
            ("SetZoom(100)", s.SetZoom(100)),
            ("SetZoom(150)", s.SetZoom(150)),
            ("SetZoom(10)", s.SetZoom(10)),
            ("SelectLayer(1)", s.SelectLayer(1)),
            ("SelectLayer(2)", s.SelectLayer(2)),
            ("SelectLayer(0)", s.SelectLayer(0)),
            ("SwitchTemplate(\"pipeline\")", s.SwitchTemplate("pipeline")),
            ("SwitchTemplate(\"unknown\")", s.SwitchTemplate("unknown")),
        ],
        static s => s.PositiveRevision && s.ValidSceneFormat && s.NonNullScene && s.ValidActiveTool && s.ValidZoomBounds && s.ValidLayerBounds && s.ValidViewLens);

    private static StateGraph UnfoldAspire(int maxStates) => UnfoldTyped(
        nameof(AspireAppState),
        typeof(AspireAppState).FullName!,
        new AspireAppState(),
        maxStates,
        static s => $"{s.Section}|{s.BaseUrl}|{s.TraceId}|{s.ReloadRevision}|{s.IsConfiguredEndpoint}",
        static s => s.Status,
        static s =>
        [
            ("SelectSection(\"resources\")", s.SelectSection("resources")),
            ("SelectSection(\"traces\")", s.SelectSection("traces")),
            ("SelectSection(\"structuredlogs\")", s.SelectSection("structuredlogs")),
            ("SelectSection(\"consolelogs\")", s.SelectSection("consolelogs")),
            ("SelectSection(\"metrics\")", s.SelectSection("metrics")),
            ("SelectSection(\"invalid-section\")", s.SelectSection("invalid-section")),
            ("FocusTrace(\"4bf92f3577b34da6a3ce929d0e0e4736\")", s.FocusTrace("4bf92f3577b34da6a3ce929d0e0e4736")),
            ("FocusTrace(\"bad/trace?id\")", s.FocusTrace("bad/trace?id")),
            ("ConnectEndpoint(\"http://localhost:18888\")", s.ConnectEndpoint("http://localhost:18888")),
            ("ConnectEndpoint(\"ftp://invalid.example\")", s.ConnectEndpoint("ftp://invalid.example")),
            ("Reload()", s.Reload()),
        ],
        static s => s.ValidBaseUrlInvariant && s.ValidSectionInvariant && s.ValidTraceDeepLinkInvariant && s.BoundedReloadInvariant && s.ValidTransitionInvariant);

    private static StateGraph UnfoldTyped<TState>(
        string name,
        string typeName,
        TState initial,
        int maxStates,
        Func<TState, string> fingerprint,
        Func<TState, string> label,
        Func<TState, IEnumerable<(string Command, Decision<TState> Outcome)>> commands,
        Func<TState, bool> checkInvariants) where TState : class
    {
        var states = new List<StateGraphNode>();
        var stateIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var transitions = new List<StateGraphTransition>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var violations = new List<ExplorerViolation>();
        var queue = new Queue<(StateGraphNode Node, TState State)>();
        var truncated = false;

        var s0 = new StateGraphNode("s0", 0, 0, label(initial), fingerprint(initial));
        states.Add(s0);
        stateIds[s0.Fingerprint] = s0.Id;
        queue.Enqueue((s0, initial));

        while (queue.Count > 0)
        {
            var (curNode, curState) = queue.Dequeue();
            if (!checkInvariants(curState))
            {
                violations.Add(new ExplorerViolation(curNode.Id, curNode.Label, "Invariant", name, $"Invariant check failed for {name}."));
            }

            foreach (var (cmd, outcome) in commands(curState))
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
                var fp = fingerprint(next);
                if (!stateIds.TryGetValue(fp, out var targetId))
                {
                    if (states.Count >= maxStates)
                    {
                        truncated = true;
                        continue;
                    }
                    targetId = $"s{states.Count}";
                    var nextNode = new StateGraphNode(targetId, states.Count, curNode.Depth + 1, label(next), fp);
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

        return new StateGraph(name, typeName, states, transitions, violations, truncated);
    }

    private static UiStateGraphSnapshot ToSnapshot(StateGraph graph)
    {
        var nodes = graph.States.Select(static s => new UiStateGraphNode(s.Id, s.Depth, s.Label)).ToArray();
        var transitions = graph.Transitions.Select(static t => new UiStateGraphEdge
        {
            FromId = t.FromId,
            ToId = t.ToId,
            Command = t.Command,
            Accepted = t.Accepted,
            Signals = [.. t.Signals],
            BrokenRules = [.. t.BrokenRules],
            Messages = [.. t.Messages],
        }).ToArray();
        var violations = graph.Violations.Select(static v => $"[{v.StateId}] {v.Kind} '{v.Name}': {v.Message}").ToArray();

        return new UiStateGraphSnapshot
        {
            Name = graph.Name,
            TypeName = graph.TypeName,
            IsHealthy = graph.IsHealthy,
            Truncated = graph.Truncated,
            States = nodes,
            Transitions = transitions,
            Violations = violations,
            Dot = graph.ToDot(),
        };
    }

    private static string BuildContextSummary(UiScreenSnapshot[] screens, UiStateGraphSnapshot[] graphs)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[Live UI Introspection]");
        sb.Append("Open screens (").Append(screens.Length).AppendLine("):");
        foreach (var screen in screens)
        {
            sb.Append("- ").Append(screen.AppId).Append(" \"").Append(screen.Title).Append("\" (").Append(screen.Kind)
                .Append(", generation ").Append(screen.Generation).Append("): ").AppendLine(screen.Summary);
        }

        if (graphs.Length > 0)
        {
            sb.AppendLine("Accordant StateGraphs:");
            foreach (var g in graphs.Take(8))
            {
                var accepted = g.Transitions.Count(t => t.Accepted);
                var guarded = g.Transitions.Length - accepted;
                sb.Append("- ").Append(g.Name)
                    .Append(": ").Append(g.States.Length).Append(" state(s), ")
                    .Append(accepted).Append(" accepted / ").Append(guarded).Append(" guarded transition(s), ")
                    .AppendLine(g.IsHealthy ? "healthy" : $"{g.Violations.Length} violation(s)");
            }
        }

        var full = sb.ToString().TrimEnd();
        return full.Length <= MaxContextSummaryChars ? full : full[..(MaxContextSummaryChars - 3)] + "...";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading a screen through the screen directory")]
    private static partial void Warn_reading_a_screen_through_the_screen_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "listing screens through the screen directory")]
    private static partial void Warn_listing_screens_through_the_screen_d(ILogger logger, Exception exception);
}
